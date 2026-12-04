# PLC HMI 应用装配

- `DatabaseSqlSugarModule` 注册数据库配置、会话及账户仓储。
- `PlcHmiPersistenceModule` 注册报警、产能及操作日志存储。
- `PlcHmiPlcModule` 注册 PLC 通讯、采集及写入服务，初始化由启动流程协调。
- `PlcHmiPlatformModule` 注册公共账户服务及 PLC HMI 的权限、凭据策略。

宿主通过 Prism 的 `DirectoryModuleCatalog` 发现装配模块。飞拍仿真在自己的 `App` 中注册 `SimulatedMachine`，由该实例创建和释放仿真运动卡。
