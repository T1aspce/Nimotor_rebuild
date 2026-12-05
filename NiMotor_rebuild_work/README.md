# NiMotor WinForms 1.1.0 全项目可读版

基于 2026-11-14 交付源码。整理范围包括窗口、图表、采集、控制、算法、存储、测试和构建脚本。

## 开发环境

- C# 5、.NET Framework 4.8、Windows 10/11 x64
- Windows Forms 和自带的 Chart 控件
- Visual Studio 需安装 .NET Framework 4.8 Targeting Pack。现场采集需要 NI-DAQmx 驱动。

## 打开和构建

用 Visual Studio 打开 `NiMotor.WinForms.sln`，启动项目选 `NiMotor.Desktop`。也可以在本目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1`，编译并运行自带测试。生成的客户端在 `bin\NiMotor控制台.exe`。

| 文件 | 职责 |
|---|---|
| Desktop/OriginalLayout.cs | 搭建菜单、工具栏、监测页和各设置区 |
| Desktop/MainForm.cs | 处理窗口操作，更新读数、波形、数据表和日志 |
| WinForms/WaveformChartPanel.cs | 创建图表，设置样式，把采样值转换成曲线坐标点 |


| 目录 | 职责 |
|---|---|
| Core | 样本和设置模型、电压换算、滤波、分析与 CRC32 |
| Application | 采集线程、控制器、实验状态和定时记录 |
| Daq | NI-DAQmx 设备校验、测量输入和控制输出 |
| Persistence | 配置和 CSV 读写、历史回放、原版 INI 导入 |
| Tests | 算法、采集、记录、窗体和现场文件的离线验证 |
