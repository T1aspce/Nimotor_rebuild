# 编译和测试

[返回项目首页](../README.md)

在 Windows 图形桌面上打开开发人员 PowerShell，工作目录设为仓库根目录。主程序和两项检测工具分别编译。

```powershell
msbuild .\NiMotor.sln /t:Rebuild /p:Configuration=Debug /p:Platform=x64
msbuild .\tests\UiChecks\UiChecks.csproj /t:Rebuild /p:Configuration=Release /p:Platform=x64
msbuild .\tools\Probe\Probe.csproj /t:Rebuild /p:Configuration=Release /p:Platform=x64
```

### 无需采集卡

```powershell
& .\bin\Tests\UiChecks.exe --offline
& .\bin\Tests\UiChecks.exe --visual
```

`--offline` 检查设备选择逻辑、换算、滤波、队列、采样时间、CSV 样例、登录布局和 270 组配置组合。通过后输出 `Offline checks passed`。`--visual` 打开窗口，检查登录、联动缩放和复原，在当前目录生成 `validation-login-after.png` 与 `validation-time-axis-after.png`。截图时请保持窗口可见。

[CheckDesigner.ps1](../tools/CheckDesigner.ps1) 可选用 Visual Studio 18 的 DTE 接口依次打开三个设计器。其他版本可以手动在 VS 中打开检查。

### 需要实体 USB-6001

先关闭占用采集卡的程序，逐条运行下列命令。每条命令结束后可用 `$LASTEXITCODE` 检查结果，零表示通过。设备检测输出含设备名和序列号，对外分享前请脱敏。

```powershell
& .\bin\Tests\UiChecks.exe
& .\bin\Tests\Probe.exe
& .\bin\Tests\Probe.exe stats
& .\bin\Tests\Probe.exe wiring
```

| 命令 | 检查内容 |
| --- | --- |
| `UiChecks.exe` 无参数 | 执行完整测试，涉及自动采集、录制、切换频率、附加窗口、暂停绘图和文件回放 |
| `Probe.exe` 无参数 | 单端模式下逐档检查八个采样率，每档三批 |
| `Probe.exe stats` | 输出各通道原始电压的最小值、最大值、均值和标准差 |
| `Probe.exe wiring` | 分别尝试默认、单端和差分三种任务配置，检查返回点数与数值有效性 |

`wiring` 只测试驱动能否按指定模式读数。传感器接线和量程需要另行核对。120000 点文件回放测试使用合成数据。

## 仓库与数据管理

仓库包含可编译源码、项目文件、设计器资源和检查工具。`.gitignore` 排除本地编译目录、学生实验记录、个人配置、临时录制、验收包和检查截图。分享问题时可附上软件模拟的复现步骤、采样率、显示缩放比例和脱敏错误信息。

发布源码前请确认项目的公开范围和授权。NI 驱动、原程序、实验室资料与学生数据不随源码分发。可执行文件可单独作为发布附件提供。
