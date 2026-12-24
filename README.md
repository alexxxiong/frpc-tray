# FrpcTray

Windows 桌面托盘里的 frpc 进程管理器。无需安装服务。需要 .NET Framework 4.8 或更高兼容版本。程序未签名。

## v0.1.1 升级说明

从 v0.1.0 升级时先退出托盘，保留原 frpc.toml，将可选配置 FrpcTray.json 改名为 frpc-tray.json，再替换程序。新版通过独立的 frpc 命令热加载，支持双横线命令和离线版本查询。

## 下载与启动

1. 从 [v0.1.1 发布页](https://github.com/alexxxiong/frpc-tray/releases/tag/v0.1.1) 下载 [FrpcTray.exe](https://github.com/alexxxiong/frpc-tray/releases/download/v0.1.1/FrpcTray.exe)、frpc.toml.example、frpc-tray.example.json 和 SHA256SUMS.txt。用 PowerShell 的 `Get-FileHash .\FrpcTray.exe -Algorithm SHA256` 核对清单。
2. 从 [frp 官方发布](https://github.com/fatedier/frp/releases) 获取支持 TOML 的 Windows 版本，把 frpc.exe 放到同一个可写目录。托盘包不含 frpc。
3. 复制 frpc.toml.example 为 frpc.toml。替换服务器、令牌、代理和管理密码。示例会把本机 8080 服务映射到服务器 18080 端口，请确认允许外部访问。可先运行 `.\frpc.exe verify -c frpc.toml`。
4. 可选复制 frpc-tray.example.json 为 frpc-tray.json，同步管理凭据和端口。双击 FrpcTray.exe，右键托盘图标管理，双击看日志。程序以自身目录为工作目录，静默运行 `frpc.exe -c frpc.toml`。全局互斥量限制整台机器只运行一个实例。

## 配置

在 frpc.toml 第一个代理表之前填写全局设置，例如

```toml
loginFailExit = false
log.to = "console"
transport.heartbeatInterval = 10
transport.heartbeatTimeout = 90
webServer.addr = "127.0.0.1"
webServer.port = 7400
webServer.user = "local-admin"
webServer.password = "REPLACE_WITH_LOCAL_PASSWORD"
```

登录失败由 frpc 自行重连。心跳间隔、超时单位为秒，按所用 frp 版本和服务端配置调整。管理接口请只监听回环地址。若无需管理接口，可删除 webServer 各行并禁用 adminPort。

```json
{"adminPort":7400,"user":"local-admin","password":"REPLACE_WITH_LOCAL_PASSWORD","probePort":8080}
```

两项端口独立，省略或填 0 即禁用。托盘使用 HTTP Basic Auth 请求本机 127.0.0.1 的 /api/status。每约 5 秒检查代理状态，并尝试连接本机 probePort。TCP 只验证本地端口可连接。配置和日志可能含敏感信息，请限制目录读取权限，不要上传。

- 绿色表示进程运行且启用的检查通过。未配置检查时只表示进程存在。
- 黄色表示配置、代理、管理接口、探针或日志写入异常。刚启动时接口可能还没就绪。
- 红色表示已停用或等待重启。异常退出后按 1、2、4、8、16、30 秒退避，稳定运行 60 秒后重置。手动停止会取消本次会话的自动重启，重新打开程序会启动 frpc。
- 修改托盘配置后可重启或 reload。菜单和 CLI 都会在同目录静默执行 `frpc.exe reload -c frpc.toml`，无需托盘 JSON，15 秒超时或非零退出码会返回失败。热加载依赖已运行的管理接口，只适用于 frpc 支持热更新的设置。修改管理端口等全局项请重启。
- 日志窗可过滤、自动滚动、复制选区或全部可见文本。关闭只隐藏窗口。清空只影响内存中最近 2000 行。标准输出和错误输出按本地日期写入 logs，每日首次写入清理早于最近 7 个自然日的本程序日志。
- 登录时启动使用 HKCU 下 Software\Microsoft\Windows\CurrentVersion\Run 的 FrpcTray 值。退出托盘或强杀外壳会通过 Job Object 终止受管进程树。

## 自动化

在运行托盘的同一用户下，通过 PowerShell 管道读取 UTF-8 JSON。Windows PowerShell 可先设置 `[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)`。

```powershell
.\FrpcTray.exe --version | ConvertFrom-Json
.\FrpcTray.exe --status | ConvertFrom-Json
.\FrpcTray.exe --reload | ConvertFrom-Json
.\FrpcTray.exe --restart | ConvertFrom-Json
.\FrpcTray.exe --logs 50 | ConvertFrom-Json
.\FrpcTray.exe --stop | ConvertFrom-Json
.\FrpcTray.exe --start | ConvertFrom-Json
```

命令也兼容省略双横线的写法。`--version` 可在托盘未运行时返回 `{"ok":true,"version":"0.1.1"}`。其他命令通过当前用户的命名管道发送。ok 表示命令是否成功，运行情况见 running、state、summary。logs 默认 100 行，可选 1 至 2000。失败退出码为 1。

## 自行编译

下载对应标签的 Source code 或克隆仓库，解压后在含 Tray.cs 和 Child.cs 的目录运行 `.\build.bat`。仅下载 bat 无法编译。脚本调用系统 Microsoft.NET 下 Framework64 或 Framework 的 v4.0.30319\csc.exe，生成单文件 FrpcTray.exe。无需 NuGet。

[构建记录](https://github.com/alexxxiong/frpc-tray/actions) 覆盖 main 推送、所有 PR、手动运行和 v 开头的标签。发布标签应匹配程序集前三段版本号。
