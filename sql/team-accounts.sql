-- SPDX-License-Identifier: Apache-2.0
-- 目标引擎：PostgreSQL 16
-- 团队账号服务于单个 laoqin 工作区。先建立或升级既有工作区，再执行本脚本。
-- 应用回退到旧版时可保留账号表，本脚本不修改原有工作区表和数据。
DO $laoqin_team_accounts$
DECLARE
    accounts oid := pg_catalog.to_regclass('public.a_team_accounts');
BEGIN
    IF pg_catalog.current_database() <> 'laoqin' THEN
        RAISE EXCEPTION USING ERRCODE = 'LQ002', MESSAGE = '请在 laoqin 数据库执行团队账号脚本。';
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_catalog.pg_class
        WHERE oid = pg_catalog.to_regclass('public.laoqin_people')
          AND relkind = 'r' AND NOT relispartition
          AND pg_catalog.obj_description(oid, 'pg_class') = 'LaoQin.ProgressManager.Relational/v2'
    ) THEN
        RAISE EXCEPTION USING ERRCODE = 'LQ001', MESSAGE = '请先初始化或升级老秦云端工作区。';
    END IF;

    IF accounts IS NOT NULL THEN
        IF NOT EXISTS (
            SELECT 1 FROM pg_catalog.pg_class
            WHERE oid = accounts AND relkind = 'r' AND NOT relispartition
              AND pg_catalog.obj_description(oid, 'pg_class') = 'LaoQin.ProgressManager.TeamAccounts/v1'
        ) THEN
            RAISE EXCEPTION USING ERRCODE = 'LQ001', MESSAGE = '无法确认同名团队账号表的归属。';
        END IF;
        RETURN;
    END IF;

    CREATE TABLE public.a_team_accounts (
        id varchar(255) PRIMARY KEY,
        username varchar(64) COLLATE "C" NOT NULL DEFAULT '' UNIQUE CHECK (username <> ''),
        person_id text NOT NULL DEFAULT '' UNIQUE,
        password_hash varchar(512) NOT NULL DEFAULT '' CHECK (password_hash <> ''),
        must_change_password boolean NOT NULL,
        revision bigint NOT NULL CHECK (revision > 0),
        create_time timestamp NOT NULL,
        update_time timestamp NOT NULL,
        status int2 NOT NULL CHECK (status IN (0, 1)),
        reserve text NOT NULL DEFAULT '',
        remark varchar(255) NOT NULL DEFAULT '',
        CHECK ((username = 'root') = (person_id = ''))
    );

    CREATE SEQUENCE public.a_team_accounts_revision_seq AS bigint
        OWNED BY public.a_team_accounts.revision;

    COMMENT ON TABLE public.a_team_accounts IS 'LaoQin.ProgressManager.TeamAccounts/v1';
    COMMENT ON COLUMN public.a_team_accounts.id IS '账号主键';
    COMMENT ON COLUMN public.a_team_accounts.username IS '归一化登录名，root 为工作区管理员';
    COMMENT ON COLUMN public.a_team_accounts.person_id IS '工作区人员标识，root 为空字符串';
    COMMENT ON COLUMN public.a_team_accounts.password_hash IS '带随机盐的密码哈希';
    COMMENT ON COLUMN public.a_team_accounts.must_change_password IS '首次登录或重置后是否需要更改密码';
    COMMENT ON COLUMN public.a_team_accounts.revision IS '会话有效版本，更名或密码改变时换用新值';
    COMMENT ON COLUMN public.a_team_accounts.create_time IS '创建时间（UTC）';
    COMMENT ON COLUMN public.a_team_accounts.update_time IS '修改时间（UTC）';
    COMMENT ON COLUMN public.a_team_accounts.status IS '账号状态，1 为启用，0 为停用';
    COMMENT ON COLUMN public.a_team_accounts.reserve IS '扩展';
    COMMENT ON COLUMN public.a_team_accounts.remark IS '备注';
    COMMENT ON SEQUENCE public.a_team_accounts_revision_seq IS '团队账号会话版本，旧版本不随账号名称复用';
END;
$laoqin_team_accounts$;
