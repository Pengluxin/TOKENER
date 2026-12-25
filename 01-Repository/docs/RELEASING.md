# TOKENER 构建与发布

在仓库根目录运行下方命令。构建和打包只在本机生成文件，发布到 GitHub 需要单独操作。

## 发布目录

运行 `package.ps1` 后，打开 `GitHub/TOKENER-v<版本号>/`。

| 文件或目录 | 在 GitHub 上的用途 |
| --- | --- |
| `01-Repository/` | 将目录内的文件和子目录放到仓库根目录，保留 .gitignore 和 .gitattributes |
| `02-Release/` | 将 TOKENERSetup.exe 和 SHA256SUMS.txt 两个文件添加到同一版 Release |
| `Release-notes.md` | 将正文粘贴到发行说明，标题用 TOKENER v 加版本号，标签使用 v 加版本号 |

纯文本源码压缩包单独保存在 `.dev/archives/`。协议原文在 `docs/legal/`，随应用嵌入。新增源码文件时同步更新打包清单。

## 环境

- Windows x64、.NET Framework 4.8、Visual Studio 2022 Build Tools，包含 Roslyn 和 vswhere。
- 构建安装包使用 PowerShell 7.2 或更高版本、curl.exe 和 tar.exe。
- 可选签名需 Windows SDK x64 的 SignTool。证书应在当前用户证书存储中可用。不要把证书私钥、口令或真实账户数据放入仓库。

## 准备构建资源

仓库和源码 ZIP 不包含图片。构建工具从现有的 TOKENER v3.5.6 安装包离线读取图标、桌宠帧和 Coffee 收款码，不启动安装程序。

- 本地发布目录已包含 `02-Release/TOKENERSetup.exe`，直接在相邻的 `01-Repository` 目录中构建即可。
- 单独使用源码时，将 v3.5.6 原版安装包放在仓库下的 `.dev/artwork/TOKENERSetup.exe`。也可放到 `dist/TOKENERSetup.exe`，但后续构建会覆盖 dist 中的文件。
- 工具只接受 SHA-256 为 `080f9f34321dc4236dc24dccfd97101d41f36838f652c2c31bd97827c3f3d473` 的安装包。图像只会写入本机 `.dev/PetFrames/`。维护者如有完整的原始素材，可直接放在本机 assets 目录构建。

## 开发检查

~~~powershell
.\build.ps1 -TestOnly
~~~

替换桌宠原画或新增动作后，运行 `.\build.ps1 -RefreshPetThumbs -TestOnly`。原画和生成的缩略图只在本机保留。如要更换构建用的基准安装包，须同步更新资源校验值和构建说明。

离线测试覆盖额度解析、任务规划、用量模拟、专注计时、重置与开工提醒、单周期与双周期复盘、日期与缺失值、CSV、账户切换、快捷键冲突、偏好保存、窗口布局和日历对比度。测试进程模拟 Codex 的标准输入和输出协议，使用临时配置，不需要登录。不要给常规离线测试加上 --live。

若明确需要在本机用真实账户手动联调，可运行 .\.dev\QuotaTests.exe --live。此选项会读取本机近期会话并查询当前账户。tests\Smoke.ps1 需要可见的 Windows 主任务栏、已确认服务条款与隐私协议、已登录 Codex、退出其他 TOKENER 实例及开启任务栏读数。

构建后可执行 `.\tests\SlideProbe.ps1`，离屏验证分段选项栏的过渡帧、快速改选与关闭动画的行为。该脚本从 .dev/stage 加载程序资源，不启动 TOKENER 或读取账户。

## 生成安装包

~~~powershell
.\release.ps1
.\package.ps1
~~~

release.ps1 会验证官方组件、LICENSE、NOTICE 及本机可执行文件的固定摘要。首次执行需要联网获取依赖，此后可复用缓存。已有完整缓存时，也可以使用 .\build.ps1 -Bundle -Test。只执行 .\build.ps1 会生成依赖本机 Codex 的开发版并覆盖 dist 下的同名程序。

package.ps1 会运行 tests/SetupChecks.ps1，先验证实际发行文件中嵌入的组件、隐私协议、卸载器和校验值。随后编译安装器的隔离副本，在 .dev 目录和临时 HKCU 测试键中测试新装、重装、故障回滚和卸载。隔离副本使用独立的事件及互斥量，不会关闭正在使用的 TOKENER。

## 可选的发布者签名

有可用的代码签名证书时，在本机显式指定证书指纹和受信任的 HTTPS 时间戳服务地址。下面的环境变量只用于传入指纹及服务地址。

~~~powershell
.\release.ps1 -SigningThumbprint $env:TOKENER_CERT_THUMBPRINT -TimestampUrl $env:TOKENER_TIMESTAMP_URL
.\tests\SetupChecks.ps1
Get-AuthenticodeSignature .\.dev\stage\TOKENER.exe, .\dist\TOKENERSetup.exe
~~~

构建顺序为签署主程序和卸载器、计算它们的校验值、嵌入安装器、签署安装器。每次签署都检查签名状态、证书指纹与时间戳。请核对当前用户的证书选取和时间戳地址。无签名参数时生成未签名版本，不能将它描述为已签名发行版。使用签名发行时应同步调整用户自述中有关未签名的提示。

## 发布前

1. 核对 App.cs、Setup.cs、app.manifest、Panel.xaml、Quota.cs 和两份自述中的版本。服务条款或隐私政策内容变化时检查 Privacy.Revision 和用户重新确认流程。
2. 使用模拟数据检查浅色、深色、登录、双周期、单周期和按量状态。确认公开目录中没有图片文件、真实账户标识、凭证、用量或机器路径。
3. 核对安装包和说明是否来自同一次构建。编译脚本会按文件名排序。对未签名版本可在相同工具链下解压源码包并复用相同的 .dev\redistrib 组件缓存，执行 .\build.ps1 -Bundle -Test 后比较安装包的 SHA-256。
4. 按上表分别提交仓库和发布附件。安装包中的 Coffee 收款码仍可由用户查看。更新已有仓库时请一并提交旧图片的移除记录，忽略规则不会自动移除已经跟踪的文件。请勿上传整个工作区、.dev 或个人测试数据。
5. 发布后手动核对目标版本、附件名称、下载链接和 SHA256SUMS.txt。准备回退时保留前一版的独立安装包和校验文件。
