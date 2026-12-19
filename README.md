# 输入法自动切换

Windows 托盘工具。鼠标点击名单内的软件时切换输入法，切出后按设置恢复输入法。

## 下载与使用

从 [Releases](https://github.com/Tohsaka-Rinnn/design-keyboard-switch/releases) 下载 Windows x64 ZIP。解压到可写入的文件夹后运行 `DesignKeyboardSwitch.exe`。

- 在两个下拉框分别配置切入和切出时的输入法。微软拼音可以保持当前模式，或指定中文模式、英文模式。
- 「扫描输入法」刷新 Windows 已启用的键盘和输入法。
- 通过 `.exe` 或其快捷方式添加软件，保存后即可使用。程序以进程文件名识别软件。
- 关闭设置窗口后，程序保留在系统托盘。双击蓝色键盘图标可重新打开设置。

- 勾选「开机自启动」后，程序会在登录 Windows 时在托盘启动。开关立即生效。

用户设置保存在程序目录的 `settings.xml`。

## 编译

在 Windows x64 上使用 PowerShell 运行 `./build.ps1`。脚本使用 Windows 的 .NET Framework C# 编译器，在 `build` 文件夹生成 `DesignKeyboardSwitch.exe`。

已在 Windows 11 x64 验证。第三方输入法是否支持直接切换中文或英文模式，取决于其 Windows 输入法接口实现。

## 贡献者

[Codex](https://github.com/codex) 参与了本工具的 C# 实现、Windows 输入法集成和测试。
