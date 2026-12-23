# XmrthGenerator

Windows 分流脚本生成器和 Tailscale 延迟测试工具。生成 Clash Neo 的 xmrth 订阅专属脚本，网页保留订阅规则，桌面 AI 客户端单独选择出口。程序不直接修改订阅、系统代理或路由。

![界面示例，设备与数值为演示数据](docs/preview.png)

## 使用

运行环境为 Windows 10/11、.NET Framework 4.8 和安装在标准目录的 Tailscale。双击 XmrthGenerator.exe。程序读取本机连接表和 Tailscale 状态，默认勾选双向 TCP 3389 已建立的远程桌面对端。其他端口或尚未打开远程桌面的在线设备可手动勾选。

### 测试延迟

1. 勾选设备，选择每台采样次数（1–300，默认 25）。
2. 点击“测试延迟”。各设备独立并行测量，单次等待上限 1200 ms，两次探测间隔 350 ms。可随时停止，保留已完成的结果。
3. 查看最近一次、平均、最低和最高往返时间与丢包率。结束时重新读取 Tailscale 路径。中继和直连状态可能变化，设备离线后请重新检测。

探测使用 Tailscale IP 上的 ICMP，不需要开启 SSRRAY。它不能直接测量远程桌面画面延迟或业务丢包。防火墙也可能阻止回应。无成功样本时延迟显示为“—”。未成功的 ICMP 应答计为丢包，本机探测异常单独计入错误，不参与丢包率计算。

### 生成分流脚本

1. 保持本机 SSRRAY 节点连接，关闭 SSRRAY 的 TUN。生成器只验证 SSRRAY.exe 在 127.0.0.1 上唯一可用的免认证 SOCKS5 监听，不验证海外节点可用性。
2. 勾选要排除的设备，确认公网直连 IP，点击“复制脚本”或“保存脚本”。未检测到直连地址时先测试延迟，或建立远程连接后重新检测。
3. 备份 xmrth 订阅原来的专属扩展脚本，再粘贴新内容。其他定制逻辑请先手动合并。保留备用远程连接后再变更 TUN。
4. Clash Neo 使用规则模式，按需启用系统代理和 TUN。AI-Exit 默认首选 SSRRAY，也可手动选择订阅中同名的 🤖AI服务 组。没有自动回退。
5. 在连接页检查新连接。ChatGPT、Codex、Gemini、Antigravity 和对应辅助进程匹配 AI-Exit。浏览器网页遵循原有订阅规则。Tailscale、RDP、SSRRAY 自身与内网走直连。

只添加选中设备的公网直连主机路由（IPv4 /32 或 IPv6 /128）。局域网已有排除规则，不写入中继地址。访问该 IP 的所有应用都会绕过 TUN。换网络或公网 IP 变化后应及时重新生成，避免保留过期排除项。不要提交实际生成的脚本、日志或真实设备截图。

## 从源码构建

使用 .NET SDK 8 或更高版本和 .NET Framework 4.8 Developer Pack。无需第三方 NuGet 依赖。

```powershell
dotnet build XmrthGenerator.sln -c Release --source .
.\tests\bin\Release\net48\Tests.exe
.\tests\bin\Release\net48\Tests.exe --preview "$PWD\preview.png"
```

测试项目是独立可执行程序，失败时退出码非零。预览测试需要 Windows 桌面，使用模拟设备及本机回环。分发仅需 src\bin\Release\net48\XmrthGenerator.exe。

## 命令行

以下命令在 PowerShell 中测试所有当前 TCP 3389 的 Tailscale 对端，并把报告写入本地。报告含对端地址和主机名。

```powershell
$exe = ".\src\bin\Release\net48\XmrthGenerator.exe"
$p = Start-Process $exe -ArgumentList '--ping 25' -RedirectStandardOutput .\latency.log -Wait -PassThru
Get-Content .\latency.log -Encoding UTF8
$p.ExitCode
```

- `--export output.js.txt` 生成当前 RDP 对端的脚本，拒绝覆盖已有文件。无会话时只包含通用排除项。
- `--test` 快速检查路由分类。
- `--ping N` 返回 0 表示采样完成（可能有部分丢包），1 表示参数无效，2 表示执行失败，3 表示没有活动 RDP 目标，4 表示至少一台全部未回应或有探测错误。
