-- SPDX-License-Identifier: Apache-2.0
-- 在 PostgreSQL 16 的 laoqin 库备份后，新开连接并完整执行。
-- 清理范围是整个工作区中 deleted = 1 的人员，包含其跨项目任务关联和团队账号。
BEGIN;
SET LOCAL lock_timeout = '10s';
SET LOCAL row_security = off;
SET LOCAL search_path = pg_catalog;

DO $cleanup_deleted_people$
DECLARE
    deleted_person_ids text[];
    removed_people bigint;
    detached_tasks bigint;
    added_events bigint;
    removed_accounts bigint;
    workspace_revision bigint;
    migration_pending integer;
    event_time text;
BEGIN
    IF pg_catalog.current_database() <> 'laoqin' THEN
        RAISE EXCEPTION '请连接老秦团队的 laoqin 数据库后执行。';
    END IF;

    -- 保证检查过归属的表在本事务内不会被替换。
    LOCK TABLE ONLY public.laoqin_admin, ONLY public.laoqin_people, ONLY public.laoqin_tasks,
               ONLY public.laoqin_timeline, ONLY public.a_team_accounts IN ACCESS SHARE MODE;
    IF EXISTS (
        SELECT 1
        FROM (VALUES
            ('public.laoqin_admin', 'LaoQin.ProgressManager.Relational/v2'),
            ('public.laoqin_people', 'LaoQin.ProgressManager.Relational/v2'),
            ('public.laoqin_tasks', 'LaoQin.ProgressManager.Relational/v2'),
            ('public.laoqin_timeline', 'LaoQin.ProgressManager.Relational/v2'),
            ('public.a_team_accounts', 'LaoQin.ProgressManager.TeamAccounts/v1')
        ) AS expected(table_name, ownership_marker)
        LEFT JOIN pg_catalog.pg_class AS relation
          ON relation.oid = pg_catalog.to_regclass(expected.table_name)
         AND relation.relkind = 'r' AND NOT relation.relispartition
        WHERE pg_catalog.obj_description(relation.oid, 'pg_class') IS DISTINCT FROM expected.ownership_marker
    ) THEN
        RAISE EXCEPTION '无法确认老秦工作区或团队账号表归属，清理已停止。';
    END IF;

    -- 沿用团队写入的加锁顺序，锁定工作区版本，再锁定待清理人员。
    SELECT admin.migration_pending INTO migration_pending
    FROM ONLY public.laoqin_admin AS admin WHERE admin.id = 1 FOR UPDATE;
    IF NOT FOUND OR migration_pending <> 0 THEN
        RAISE EXCEPTION '工作区尚未初始化或仍待迁移，清理已停止。';
    END IF;

    deleted_person_ids := ARRAY(
        SELECT person.id FROM ONLY public.laoqin_people AS person
        WHERE person.deleted = 1 ORDER BY person.id FOR UPDATE
    );
    IF cardinality(deleted_person_ids) = 0 THEN
        RAISE NOTICE '删除人员 0 位，解除任务关联 0 项，删除团队账号 0 个。';
        RETURN;
    END IF;

    event_time := pg_catalog.to_char(pg_catalog.clock_timestamp() AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"');
    -- 保留日期与原时间线。已完成任务仍可用于历史排期展示。
    WITH affected_tasks AS MATERIALIZED (
        SELECT task.id, task.person_id, task.status AS previous_status, person.name AS previous_owner,
               (task.status <> '已完成'
                AND task.plan_start ~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}$'
                AND task.plan_end ~ '^[0-9]{4}-[0-9]{2}-[0-9]{2}$'
                AND pg_catalog.pg_input_is_valid(task.plan_start, 'date')
                AND pg_catalog.pg_input_is_valid(task.plan_end, 'date')
                AND (task.in_gantt = 1 OR NOT EXISTS (
                    SELECT 1 FROM ONLY public.laoqin_timeline AS event
                    WHERE event.task_id = task.id AND event.event_kind = '退出本次排期'
                ))) AS left_schedule
        FROM ONLY public.laoqin_tasks AS task
        JOIN ONLY public.laoqin_people AS person ON person.id = task.person_id
        WHERE person.id = ANY(deleted_person_ids)
    ), changed_tasks AS (
        UPDATE ONLY public.laoqin_tasks AS task
           SET person_id = NULL, in_gantt = 0,
               status = CASE WHEN affected.previous_status = '执行中' THEN '待执行' ELSE affected.previous_status END
          FROM affected_tasks AS affected
         WHERE task.id = affected.id AND task.person_id = affected.person_id
        RETURNING task.id, task.name, task.priority, task.status, task.plan_start, task.plan_end,
                  affected.previous_status, affected.previous_owner, affected.left_schedule
    ), new_events AS (
        INSERT INTO public.laoqin_timeline (
            id, task_id, sort_order, event_at, event_kind, before_status, after_status,
            priority, task_name, person_name, plan_start, plan_end, detail
        )
        SELECT pg_catalog.replace(pg_catalog.gen_random_uuid()::text, '-', ''), task.id,
               COALESCE((SELECT min(event.sort_order) - 1 FROM ONLY public.laoqin_timeline AS event
                         WHERE event.task_id = task.id), 0),
               event_time, CASE WHEN task.left_schedule THEN '退出本次排期' ELSE '移除负责人' END,
               task.previous_status, task.status, task.priority, task.name, '未分配',
               COALESCE(task.plan_start, ''), COALESCE(task.plan_end, ''),
               '负责人：' || task.previous_owner || ' → 未分配'
               || CASE WHEN task.left_schedule THEN E'\n当前排期：已纳入 → 未纳入' ELSE '' END
               || E'\n操作人（数据库会话）：' || SESSION_USER
        FROM changed_tasks AS task
        RETURNING task_id
    )
    SELECT (SELECT count(*) FROM changed_tasks), (SELECT count(*) FROM new_events)
    INTO detached_tasks, added_events;
    IF detached_tasks <> added_events THEN
        RAISE EXCEPTION '解绑任务数与新增时间线数不一致，清理已回滚。';
    END IF;

    DELETE FROM ONLY public.a_team_accounts AS account
    WHERE account.person_id = ANY(deleted_person_ids) AND account.person_id <> '' AND account.username <> 'root';
    GET DIAGNOSTICS removed_accounts = ROW_COUNT;

    DELETE FROM ONLY public.laoqin_people AS person
    WHERE person.id = ANY(deleted_person_ids) AND person.deleted = 1;
    GET DIAGNOSTICS removed_people = ROW_COUNT;
    IF removed_people <> cardinality(deleted_person_ids) THEN
        RAISE EXCEPTION '删除人员数与待清理人数不一致，清理已回滚。';
    END IF;

    -- 推进版本，拒绝旧客户端使用清理前的快照回写。
    UPDATE ONLY public.laoqin_admin SET data_generation = data_generation + 1 WHERE id = 1
    RETURNING data_generation INTO workspace_revision;
    RAISE NOTICE '删除人员 % 位，解除任务关联 % 项，删除团队账号 % 个，工作区版本 %。',
        removed_people, detached_tasks, removed_accounts, workspace_revision;
END;
$cleanup_deleted_people$;

COMMIT;
