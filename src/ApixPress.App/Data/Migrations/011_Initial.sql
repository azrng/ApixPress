-- T168 接口树手工排序：request_cases 新增 sort_order（0=未参与手动排序，树回退名称序）。
-- 列的添加放在 DatabaseInitializer.UpgradeLegacyWorkspace 的 EnsureColumn（幂等），
-- 本文件保持空操作：迁移回退重跑场景（delete from schema_migrations 后重放）不会因重复 ALTER 报 duplicate column。
select 1;
