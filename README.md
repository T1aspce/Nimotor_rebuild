# NiMotor 飞轮调速特性参数实验系统

NiMotor 是面向机械原理实验的 Windows 桌面程序。学生可以观察转速、转矩、负载和光电位置四路信号，保存一段实验数据，再打开文件对照波形。教师可以用 Visual Studio 的 WinForms 设计器编辑登录页、主界面和波形控件。

**硬件范围**　当前支持 NI USB-6001 的四路模拟量输入。电动机、曲轴和内燃机等选项只记录界面选择。程序没有实现继电器输出或电机启停控制。“记录启停段”只保存所选时段的输入数据。

## 快速启动

| 用途 | 环境 |
| --- | --- |
| 编译、修改界面 | Windows x64、Visual Studio、“.NET 桌面开发”工作负载、.NET Framework 4.8 开发工具包 |
| 运行编译好的程序 | Windows x64、.NET Framework 4.8 运行环境 |
| 读取采集卡 | 另需支持 USB-6001 的 NI-DAQmx 驱动，程序通过 `nicaiu.dll` 调用驱动 |
| 没有采集卡 | 使用正弦信号测试、CSV 回放或离线检查 |

1. 将源码解压到有写入权限的目录，打开 [NiMotor.sln](NiMotor.sln)。解决方案只加载主程序，检测工具和测试项目单独编译。
2. 选择 `Debug | x64`，按 `F5` 调试，或按 `Ctrl+F5` 直接启动。发布时切换为 `Release | x64`，输出文件是 `bin\Release\NiMotor.exe`。
3. 在“实验登录”填写学号和姓名，选择接线方式和数据目录。点击“确定”后，程序创建 `Dat\学号-姓名`，并在主窗体显示约 3 秒后尝试连接采集卡。
4. 在底部状态栏确认数据来源。没有设备时可以等连接提示结束，再进入“飞轮实验 → 正弦信号测试”。

也可以在 Visual Studio 的开发人员 PowerShell 中进入源码根目录，运行以下命令。

```powershell
msbuild .\NiMotor.sln /t:Rebuild /p:Configuration=Release /p:Platform=x64
& .\bin\Release\NiMotor.exe
```

## 第一次试用

1. 选择“飞轮实验 → 正弦信号测试”，等待约 2 秒，观察第一批曲线。测试信号按 600 Hz 生成，每批 1200 点。测试期间坐标范围会临时扩大。
2. 把鼠标移到绘图区滚动滚轮，或按住左键沿水平方向拖选。上下两幅图应显示相同时间段。双击绘图区或点击“复原缩放”恢复当前缓存的全部范围。
3. 取消“更新曲线图形”可暂停绘图。后台采集和已开始的录制仍会继续。重新勾选后从后续批次继续绘制。
4. 选 1 周并点击“保存数据”。使用测试学号时可以检查文件名是否带有 `模拟_` 前缀。等待保存完成，再选择“读取数据文件…”打开该 CSV。
5. 再次选择正弦测试可结束测试。需要读取实卡时，停止测试后检查接线模式，点击“开始采集”。

## 按任务查找

| 想做什么 | 阅读文档 | 对应目录 |
| --- | --- | --- |
| 修改登录页、按钮和菜单 | [VS 界面开发](docs/UI-Development.md) | [Forms](src/NiMotor/Forms/) |
| 修改曲线、坐标轴和缩放 | [波形图与时间轴](docs/Chart.md) | [Controls](src/NiMotor/Controls/) |
| 连接采集卡、排查读数问题 | [USB-6001 与实验操作](docs/Hardware.md) | [Probe](tools/Probe/) |
| 理解电压换算与滤波 | [数据采集](docs/Acquisition.md) | [Acquisition](src/NiMotor/Acquisition/) |
| 理解程序流程、CSV 和配置 | [系统架构](docs/Architecture.md) | [Data](src/NiMotor/Data/) · [Configuration](src/NiMotor/Configuration/) |
| 编译检测工具、运行回归测试 | [编译和测试](docs/Testing.md) | [tests](tests/) · [tools](tools/) |

## 仓库结构

```text
NiMotor.sln       在 Visual Studio 中打开此文件
src/NiMotor/      主程序、窗体、图表和采集逻辑
tests/UiChecks/   离线、界面和实卡检查
tools/            采集卡检测工具和设计器检查脚本
docs/             操作与维护文档
```
