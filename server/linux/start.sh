#!/bin/sh
set -eu
umask 077

directory=$(CDPATH= cd -P -- "$(dirname -- "$0")" && pwd)
cd "$directory"
service="$directory/LaoQin.ProgressManager.Server"
pid_file="$directory/laoqin.pid"
log_file="$directory/laoqin.log"

ensure_executable() {
    if [ ! -f "$1" ]; then
        printf '缺少发布文件 %s，请重新解压服务端包。\n' "$1" >&2
        return 1
    fi
    if [ ! -x "$1" ]; then
        if ! chmod u+x -- "$1" || [ ! -x "$1" ]; then
            printf '无法执行 %s，请核对文件所有者和部署目录的挂载选项。\n' "$1" >&2
            return 1
        fi
    fi
}

# 同一目录的启动和关闭操作串行执行。
exec 9>"$directory/.laoqin.lock"
if ! flock -n 9; then
    printf '%s\n' '正在执行启停操作，请稍后重试。' >&2
    exit 1
fi

if [ -f "$pid_file" ]; then
    pid=$(cat -- "$pid_file")
    case "$pid" in
        ''|0*|1|*[!0-9]*) ;;
        *)
            executable=$(readlink -- "/proc/$pid/exe" 2>/dev/null || true)
            if [ "$executable" = "$service" ] || [ "$executable" = "$service (deleted)" ]; then
                printf '老秦服务已运行，PID %s。\n' "$pid"
                exit 0
            fi
            ;;
    esac
    rm -f -- "$pid_file"
fi

if [ ! -r "$directory/appsettings.json" ]; then
    printf '%s\n' '请确认同目录的 appsettings.json 可读。' >&2
    exit 1
fi

ensure_executable "$service"
ensure_executable "$directory/stop.sh"
set -- "$service" "$@"
if [ -d "$directory/runtime" ]; then
    ensure_executable "$directory/runtime/ld.so"
    # 兼容包的库查找路径仅作用于服务进程。
    set -- env -u LD_PRELOAD -u LD_AUDIT "LD_LIBRARY_PATH=$directory/runtime" "$@"
fi

# 后台进程继承日志重定向，并在执行时释放控制锁。
nohup "$@" >> "$log_file" 2>&1 </dev/null 9>&- &
pid=$!
printf '%s\n' "$pid" > "$pid_file"
sleep 1
if [ "$(readlink -- "/proc/$pid/exe" 2>/dev/null || true)" != "$service" ]; then
    if kill -0 "$pid" 2>/dev/null; then
        printf '暂时无法确认服务进程，PID %s。请查看 laoqin.log。\n' "$pid" >&2
        exit 1
    fi
    wait "$pid" 2>/dev/null || true
    rm -f -- "$pid_file"
    printf '老秦服务启动失败，日志位于 %s。\n' "$log_file" >&2
    tail -n 12 -- "$log_file" >&2
    exit 1
fi

printf '老秦服务已在后台启动，PID %s。\n' "$pid"
printf '%s\n' '查看启动进度和监听地址：tail -f laoqin.log'
