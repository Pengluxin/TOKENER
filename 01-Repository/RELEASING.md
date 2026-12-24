# TOKENER 构建与发布

此流程仅在本机整理文件。没有上传、遥测或自动更新步骤。

## 环境

- Windows x64、.NET Framework 4.8、Visual Studio 2022 Build Tools，包含 Roslyn 和 vswhere。
- 独立版打包使用 PowerShell 7.2 或更高版本、curl.exe 和 tar.exe。
- 可选签名需 Windows SDK x64 的 SignTool。证书应在当前用户证书存储中可用。不要把证书私钥、口令或真实账户数据放入仓库。

## 开发检查

~~~powershell
.\build.ps1 -TestOnly
~~~

离线测试覆盖额度解析、提醒、日期与缺失值、CSV、账户切换、快捷键冲突、偏好保存、窗口布局和日历对比度。测试进程模拟 Codex 的标准输入和输出协议，使用临时配置，不需要登录。不要给常规离线测试加上 --live。

若明确需要在本机用真实账户手动联调，可运行 .\.dev\QuotaTests.exe --live。此选项会读取本机近期会话并查询当前账户。tests\Smoke.ps1 需要可见的 Windows 主任务栏、已确认隐私协议、已登录 Codex、退出其他 TOKENER 实例及开启任务栏读数。

构建后可执行 `.\tests\SlideProbe.ps1`，离屏验证分段选项栏的过渡帧、快速改选与关闭动画的行为。该脚本从 dist 加载程序资源，不启动 TOKENER 或读取账户。

## 生成独立版

~~~powershell
.\release.ps1
.\tests\SetupChecks.ps1
~~~

release.ps1 会验证官方组件、LICENSE、NOTICE 及本机可执行文件的固定摘要。首次执行需要联网获取依赖，此后可复用缓存。已有完整缓存时，也可以使用 .\build.ps1 -Bundle -Test。只执行 .\build.ps1 会生成依赖本机 Codex 的开发版并覆盖 dist 下的同名程序。

SetupChecks.ps1 先验证实际发行文件中嵌入的组件、隐私协议、卸载器和校验值。随后编译安装器的隔离副本，在 .dev 目录和临时 HKCU 测试键中测试新装、重装、故障回滚和卸载。隔离副本使用独立的事件及互斥量，不会关闭正在使用的 TOKENER。

## 可选的发布者签名

有可用的代码签名证书时，在本机显式指定证书指纹和受信任的 HTTPS 时间戳服务地址。下面的环境变量只用于传入指纹及服务地址。

~~~powershell
.\release.ps1 -SigningThumbprint $env:TOKENER_CERT_THUMBPRINT -TimestampUrl $env:TOKENER_TIMESTAMP_URL
.\tests\SetupChecks.ps1
Get-AuthenticodeSignature .\dist\TOKENER.exe, .\dist\TOKENERSetup.exe
~~~

构建顺序为签署主程序和卸载器、计算它们的校验值、嵌入安装器、签署安装器。每次签署都检查签名状态、证书指纹与时间戳。请核对当前用户的证书选取和时间戳地址。无签名参数时生成未签名版本，不能将它描述为已签名发行版。使用签名发行时应同步调整用户自述中有关未签名的提示。

## 发布前

1. 核对 App.cs、Setup.cs、app.manifest、Panel.xaml、Quota.cs 和两份自述中的版本。隐私政策内容变化时检查 Privacy.Revision 和用户重新确认流程。
2. 使用模拟数据生成预览，确认没有真实账户标识、凭证、用量或机器路径。检查浅色、深色、登录、双周期、单周期和按量状态。
3. 检查安装包、免安装版和说明是否来自同一次构建。编译脚本会按文件名排序。对未签名版本可在相同工具链下解压源码包并复用相同的 .dev\redistrib 组件缓存，执行 .\build.ps1 -Bundle -Test 后比较两个程序的 SHA-256。运行 .\package.ps1 在 .dev 下生成待发布目录，脚本不访问 GitHub。
4. 将 01-Repository 中的内容作为仓库文件。将 02-Release 中的两个程序、README.txt、PRIVACY.md 和 SHA256SUMS.txt 作为同一 GitHub Release 的附件。不要把 .dev 或本地测试数据上传到仓库。
5. 发布后手动核对目标版本、附件名称、下载链接和 SHA256SUMS.txt。准备回退时保留前一版的独立安装包和校验文件。
