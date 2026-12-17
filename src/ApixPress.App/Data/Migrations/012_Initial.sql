-- 目录移动范围查询按项目、类型、父路径和排序号定位目标目录同级项。
CREATE INDEX IF NOT EXISTS ix_request_cases_project_folder_order
    ON request_cases(project_id, entry_type, folder_path, sort_order);
