# 用 Visual Studio 修改界面

[返回项目首页](../README.md)

打开 [NiMotor.sln](../NiMotor.sln)，在 `NiMotor` 项目中展开 `Forms` 找到两个窗体，展开 `Controls` 找到图表。

在解决方案资源管理器中右击下表第一列的 `.cs` 文件，选择“查看设计器”或按 `Shift+F7`。选中控件后按 `F4` 查看属性。按 `F7` 返回代码。建议先修改一个按钮的 `Text`，再按 `F5` 查看运行效果。

| 设计器入口 | 适合在属性窗口修改 | 运行时逻辑 |
| --- | --- | --- |
| [ExperimentLogin.cs](../src/NiMotor/Forms/ExperimentLogin.cs) | 学号、姓名、接线、文件夹及确认按钮 | `Populate` 回填选项，`DirectoryFor` 生成目录 |
| [MainForm.cs](../src/NiMotor/Forms/MainForm.cs) | 菜单、工具栏、右侧参数区、状态栏 | `BindAcquisitionControls` 绑定采集与曲线操作，`BindWindowCommands` 处理窗口和菜单，`UpdateControls` 决定可用状态 |
| [Scope.cs](../src/NiMotor/Controls/Scope.cs) | Chart、图例、系列和两个 ChartArea | `LoadSamples` 追加数据，`SetWindow` 同步缩放，`DrawAxisTitles` 绘制轴标题 |

### 三个常见修改

**改登录页文字。** 在设计器里选择 `idLabel` 或 `nameLabel`，保留 `AutoSize = True`。较长文字要给输入框留出空间。用真实显示缩放比例打开登录页，输入 `0123456789` 和测试姓名，检查首字符、边框和光标。

**改按钮行为。** 在属性窗口改 `Text` 可以保留现有事件绑定。需要改动作时，在 `MainForm.cs` 中搜索控件的 `Name` 和 `.Click +=`。已有手工绑定的按钮不要在设计器里再重复绑定。某个按钮运行时变灰时，先查看 `UpdateControls`。

**改曲线。** 在 `Scope` 设计器中选中 `chart`，打开 `ChartAreas` 或 `Series` 集合。上图区名为 `torqueForce`，下图区名为 `speedPosition`。修改默认纵轴范围时同步检查主窗体的上下限文本和 `BindRange`。正弦测试会临时覆盖范围，横轴刻度由 `SetWindow` 更新。

`*.Designer.cs` 保存设计器生成的布局。业务代码放在对应的分部类中。新增源文件时同步检查使用它的 `.csproj`，这些项目显式列出编译文件。

## 练习：修改“保存数据”按钮

1. 打开 `Forms/MainForm.cs` 的设计器，选中“保存数据”按钮。
2. 按 `F4`，确认 `(Name)` 为 `save`。把 `Text` 改成“保存实验数据”，保留 `(Name)`。
3. 检查按钮宽度和相邻控件的间距，按 `F5` 运行。选择正弦信号测试，等状态栏显示数据来源后再试保存。
4. 如需改变保存逻辑，在 `BindAcquisitionControls` 找到 `save.Click`，沿 `Save(false)` 查看文件选择和录制时长。

更多操作见[波形图调整](Chart.md)和[界面检查](Testing.md)。
