#!/bin/sh
set -eu
umask 077

directory=$(CDPATH= cd -P -- "$(dirname -- "$0")" && pwd)
service="$directory/LaoQin.ProgressManager.Server"
pid_file="$directory/laoqin.pid"

# 持有同一个控制锁，防止关闭期间再次启动。
exec 9>"$directory/.laoqin.lock"
if ! flock -n 9; then
    printf '%s\n' '正在执行启停操作，请稍后重试。' >&2
    exit 1
fi

if [ ! -f "$pid_file" ]; then
    printf '%s\n' '当前目录没有可停止的老秦服务。'
    exit 0
fi

pid=$(cat -- "$pid_file")
is_service() {
    case "$pid" in
        ''|0*|1|*[!0-9]*) return 1 ;;
    esac
    executable=$(readlink -- "/proc/$pid/exe" 2>/dev/null || true)
    [ "$executable" = "$service" ] || [ "$executable" = "$service (deleted)" ]
}

if ! is_service; then
    rm -f -- "$pid_file"
    printf '%s\n' '老秦服务已停止。'
    exit 0
fi

# 只给已核对的服务进程发送终止信号，并等待它处理完在途请求。
if ! kill -TERM "$pid" && is_service; then
    exit 1
fi
seconds=0
while is_service; do
    if [ "$seconds" -ge 35 ]; then
        printf '等待老秦服务停止超时，PID %s。请查看 laoqin.log。\n' "$pid" >&2
        exit 1
    fi
    sleep 1
    seconds=$((seconds + 1))
done

rm -f -- "$pid_file"
printf '%s\n' '老秦服务已停止。'
