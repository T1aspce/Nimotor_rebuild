# 系统架构与源码导航

[返回项目首页](../README.md)

主程序在一个 WinForms 工程内。窗体负责接收操作，采集模块提供四路数据，图表和录制模块使用同一批样本。测试和检测工具通过项目链接编译共享源码。

## 数据流

```text
USB-6001 → AnalogCard.Read → Acquisition.ConvertBlock → InputQueue
                                                           ↓
正弦测试 → MainForm.TestBlock ──────────────────────→ MainForm.Run
                                                           ├─ SampleClock.Take 生成时间列
                                                           ├─ Recording.Write 写入文件
                                                           └─ Scope.Plot 更新曲线
CSV → Recording.Load → Scope.Replay
```

## 从哪里开始读

1. 从 [Program.cs](../src/NiMotor/Program.cs) 查看登录和配置加载。
2. 在 [MainForm.cs](../src/NiMotor/Forms/MainForm.cs) 跟踪 `Begin → Run → EndSession`，了解一次采集从启动到释放的过程。
3. 从 `Run` 分别跟进 `RecordBlock` 和 `Scope.Plot`，对照保存与显示的处理顺序。

| 文件 | 维护内容 |
| --- | --- |
| [Program.cs](../src/NiMotor/Program.cs) | 程序入口、登录顺序和退出保存 |
| [ExperimentSettings.cs](../src/NiMotor/Configuration/ExperimentSettings.cs) | 二进制配置、CRC 校验及默认值 |
| [AnalogCard.cs](../src/NiMotor/Acquisition/AnalogCard.cs) | 驱动调用、设备选择、身份核对和任务释放 |
| [Acquisition.cs](../src/NiMotor/Acquisition/Acquisition.cs) | 时间累加、通道换算、滤波、后台读取与队列 |
| [Recording.cs](../src/NiMotor/Data/Recording.cs) | GBK 文件、临时写入、统计与回放校验 |
| [UiChecks.cs](../tests/UiChecks/UiChecks.cs) | 离线、界面和实卡回归检查 |
| [Probe.cs](../tools/Probe/Probe.cs) | 独立的实卡读数、接线模式与采样率检查 |

## 保存、回放与配置

登录时可以选择桌面或程序目录下的 `Dat`。常规保存的 1、2、3、4、5 周分别对应 2、4、6、7、9 秒。启停段可选 10、15、20、25、30、45、60、90、120 秒。文件名中的 `FW0`、`FW1` 表示两种工况，`MEOn` 和 `MEOff` 表示手动标记的启动段和停机段。

CSV 使用 GBK 编码、英文逗号、小数点和三位小数。下面是便于检查导入的两行示例数据。

```csv
序号,时间/秒,转速/rpm,转矩/Nm,负载/N,位置开关/5v
0,0.000,500.000,0.000,5.000,0.000
1,0.001,500.500,0.010,5.020,5.000
```

- 正常保存时末尾添加 `min:` 和 `max:` 两行，对 B 至 E 列写入统计公式。回放读到统计行就停止。数据至少两行，时间严格递增，每通道最多 120000 点。
- 写入期间使用带随机后缀的 `.partial` 文件。完成数据和统计行写入后才替换目标 CSV。中断时已写入的部分可用于检查，零点文件会清除。回放部分文件时请保留“未完成”的标识。
- 程序先读取 `%LOCALAPPDATA%\NiMotor_Reconstruction\NiMotor.ini`，其次尝试程序目录下的同名文件。两者都无效时使用默认值。该文件是 8192 字节的二进制配置，包含校验值，不能按普通文本 INI 编辑。
- 正常关闭主窗体时，程序将接线方式、周数、启停段时长和启停段保存选项写入当前用户目录。学生实验文件另存于 `Dat`。
