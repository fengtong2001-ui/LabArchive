# Windows 版交接说明

更新日期：2026-12-08

## 目标与当前状态

用户目标：把 Windows 版“还没做 / 没验证的”全部完成，并产出可在 Windows 正常使用的版本。

当前**尚未完成**。已经有大量实现和部分真实验证，但不能把测试通过或编译成功当作完成证据。继续工作时必须完成文末的 prompt-to-artifact 审计。

- 仓库：`E:\archive`
- Windows 工程：`E:\archive\win`
- 当前分支：`main`
- 工作树有大量未提交修改和新增文件；**不要 reset、clean、checkout 丢弃**。
- 用户没有授权 commit 或 push；交接后也不要自动提交或推送。
- 当前测试用 app 仍在运行：PID `27748`，窗口标题“实验档案 — labarchive-qa”。PID 下次会变化。
- Windows 版本号已改为 `0.3.0`：`win/version.props`。
- 最近一次 app 构建成功，0 warning / 0 error。
- 最近一次完整 Core 测试是 **147/147 通过**，但那是在最后的公式显示修改和本轮 Specialist UI 修复之前；必须重跑。

## 本轮已经修复的实际问题

1. `MainWindow.Specialist.cs` 的 `OnSpecialistPrismSheetChanged`
   - 增加 `_suppressSheetSelection`  guard，避免 Prism 工作表选择事件递归造成 WinUI 栈溢出崩溃（`0xc00000fd`）。

2. `MainWindow.Specialist.cs` 的 `OpenSpecialistPrismSheet`
   - 第一行数据原来被错误标记为 `header: r == 0`，导致首行修改被 `SpecialistPrismChanges()` 跳过。
   - 已改为 `rows.Add(new RowItem(r, cells));`。

3. `MainWindow.Specialist.cs` 的 `ChooseSpecialistActionAsync`
   - ContentDialog 关闭后立即替换主界面内容曾导致 WinUI 原生崩溃（`0xc000027b`）。
   - 现在在 `ShowAsync()` 返回后通过 `DispatcherQueue` 延后到下一个 UI 回调再继续。

4. 之前已修复、仍需保持：
   - XLSX 单元格 `TextChanged` 只更新当前 `DataContext` 的 `CellItem`，避免虚拟化串值。
   - XLSX 公式无缓存值时显示公式文本。
   - ImageJ 启动后不能立即删除 spool，否则外部宏来不及写 CSV。
   - ImageJ ROI 宏会等待用户选区，并处理非 stack 图片。
   - 更新检查忽略 macOS `v1.x` 标签，只匹配 `win-v0.x`；release notes 增加 GitHub raw fallback。
   - Prism 状态在切换/清空预览时重置，避免串文件草稿。

## 已完成并有真实证据的验证

### Prism PZFX

QA 文件：`E:\C_moved\Temp\labarchive-qa\editable.pzfx`

已通过 UI 完成：

- 只读预览正常显示。
- 编辑模式正确锁定表头、标题行、Excluded 单元格。
- 将 A2 从 `4` 改为 `44`，保存到原文件成功。
- 保存后文件确实变为 `<d>44</d>`，其余结构和数值保持不变。
- 生成备份：
  `E:\C_moved\Temp\labarchive-qa\.实验档案备份\editable-保存前-20261208-220517-2498c9a4.pzfx`
- 备份中 A2 仍为 `4`。
- 界面显示“已保存”，并注明通过 `PrismBook.Load` 复核。
- 保存后 app 继续运行，无崩溃。

重要 UI 自动化经验：

- Prism 表格的 UIA Edit 顺序通常是：
  - `0` 搜索框
  - `1` A 列表头
  - `2` B 列表头
  - `3` 第一行标题“对照”
  - `4` 第二行标题“处理”
  - `5` A2 数值 `4`
  - `6` B2 数值 `5`
- 虚拟化或布局变化可能改变顺序。编辑前先运行：
  ```powershell
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File E:/C_moved/Temp/labarchive-test.ps1 -Action textpatterns
  ```
  找到 `readonly=False` 且文本为目标数值的索引，再用 `edit-value`。
- 原生键盘自动输入不稳定；对可写单元格使用 UIA `ValuePattern.SetValue` 更可靠：
  ```powershell
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File E:/C_moved/Temp/labarchive-test.ps1 -Action edit-value -Index 5 -Text '44'
  ```

### 之前已完成的核心/UI 验证

- XLSX 实际编辑 B2、保存、备份、公式与样式保留。
- 多工作表 Core 回归测试：编辑第二张表时第一张表和 styles XML 字节不变。
- DOCX/PPTX 安全文本提取与预览接入；PPTX 可见文本已确认。
- PDF 首页渲染和下一页按钮已激活；第二页尚未视觉确认。
- DOCX 重新生成后的预览尚未最终视觉确认。
- 备份目录 ACL 已有实现和测试。
- Office 文档宏、ActiveX、嵌入对象、外链、签名、DTD/ENTITY 等拒绝路径已有 Core 测试。

## 当前卡点与下一步

### 1. FCS 预览必须重试

- `sample.fcs` 是无效 fixture，出现错误对话框是预期行为。
- 已重新生成有效 fixture：
  `E:\C_moved\Temp\labarchive-qa\valid.fcs`
- 该文件包含正确 `$TOT`、`$PAR` 等关键词，TEXT 区段后追加 4 字节事件数据，大小 101 B。
- 最后一条“关闭错误框 → 刷新 → 选择 valid.fcs → 查看 FCS 采集元数据”的命令被用户拒绝，**尚未执行**。
- 继续时先确认 app 仍在运行，然后重试该流程并截图。
- 不要再用旧 `sample.fcs` 判断 FCS 功能失败。

### 2. WSP 预览

- 选择 `sample.wsp`，点击“专用格式” → “查看 WSP 样本引用”。
- 确认对话框显示引用数量、文件名和“档案内可找到 / 未确认在档案内”。
- 若 fixture 无效，参考 `tests/LabArchive.Core.Tests/SpecialistFormatsTests.cs` 的 Workspace fixture 生成有效样本。

### 3. 重新确认 DOCX、PDF、XLSX UI

- DOCX：选择 `sample.docx`，确认“实验记录正文”“第一组均值 12.5”和表格内容可见。
- PDF：选择 `multipage.pdf`，确认第一页，再点“下一页”，确认第二页内容变化。
- XLSX：选择 `multi.xlsx`，进入编辑，切到第二张表“备注”，修改一个单元格并保存；确认第一张表、公式、样式不变，备份正确。

### 4. 补齐此前未验证项

逐项执行并保存截图/文件证据，不能只凭代码判断：

- 排序下拉框。
- 另存副本（至少文本/CSV/XLSX/Prism 各一条代表性路径）。
- 用默认应用打开。
- 在资源管理器中显示。
- 真实联网更新检查。
  - 当前版本 `0.3.0`，可能没有更新的 `win-v` 标签，因此“没有新版本”也是有效结果。
  - 必须确认网络失败不会崩溃，并记录实际提示。
- ImageJ/Fiji：
  - 当前机器没有发现可用 ImageJ/Fiji 可执行文件。
  - 必须实际运行一次完整流程：选图片 → 整图或 ROI → 启动 → 生成 CSV → 检查并归档 → 验证 receipt/CSV。
  - 若需要下载便携版，先确认来源和权限；不要用 mock 结果冒充真实 round trip。

### 5. 清理与文档

- `src/LabArchive.App/App.xaml.cs` 仍有临时 `FirstChanceException` / `UnhandledException` 文件日志，发布前删除或降级为正式错误报告机制。
- 可删除本轮临时诊断文件：
  `E:\C_moved\Temp\LabArchive-prism-debug.log`
- `win/README.md` 的迁移表和“已验证 / 未验证”章节严重过时，仍写着 PDF、Office、XLSX、Prism 未实现。必须按最终证据重写。
- `win/RELEASENOTES.md` 缺少 `# 0.3.0`，且 0.2.0 仍宣称主要功能缺失。必须补 0.3.0 公告。
- README 第 43 行仍写 `win-v0.1.1` 标签示例，建议改成当前版本线说明。

### 6. 测试、打包、最终审计

必须执行：

```powershell
C:\Users\FT\.dotnet\dotnet.exe test tests/LabArchive.Core.Tests/LabArchive.Core.Tests.csproj -c Release --nologo
```

```powershell
C:\Users\FT\.dotnet\dotnet.exe build src/LabArchive.App/LabArchive.App.csproj -c Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64 --nologo
```

```powershell
pwsh build/publish.ps1
```

预期包名：

```text
LabArchive-win-0.3.0-x64.zip
```

打包后必须：

1. 解压到干净目录。
2. 从解压目录直接启动，不依赖源码目录。
3. 至少验证：打开档案、文本/CSV/XLSX/PDF/DOCX/PPTX 预览、一次编辑保存、Prism 保存、专用格式对话框、更新检查。
4. 检查包内版本显示为 `0.3.0`。
5. 做一次完整 prompt-to-artifact 审计后才允许把 goal 标为 complete。

## 常用命令

构建 app：

```powershell
C:\Users\FT\.dotnet\dotnet.exe build src\LabArchive.App\LabArchive.App.csproj -c Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64 --nologo
```

运行 Core 测试：

```powershell
C:\Users\FT\.dotnet\dotnet.exe test tests\LabArchive.Core.Tests\LabArchive.Core.Tests.csproj -c Release --nologo
```

启动 app：

```powershell
Start-Process "E:\archive\win\src\LabArchive.App\bin\x64\Debug\net8.0-windows10.0.19041.0\win-x64\LabArchive.App.exe"
```

UI 辅助脚本：

- `E:\C_moved\Temp\labarchive-test.ps1`
- 常用 action：
  - `select-name -Name sample.docx`
  - `button-invoke -Name '专用格式'`
  - `button-invoke -Name '保存到原文件'`
  - `textpatterns`
  - `edit-value -Index 5 -Text '44'`
  - `edits`
  - `focused`
- 注意：通过 Git Bash 传中文参数时，控制台回显可能乱码，但参数本身通常正确；以 UIA 是否找到元素和截图为准。

截图：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File E:/C_moved/Temp/capture-window.ps1
```

截图输出：`E:\C_moved\Temp\labarchive-window.png`

QA 根目录：`E:\C_moved\Temp\labarchive-qa`

## 重要文件

实现：

- `win/src/LabArchive.App/MainWindow.xaml`
- `win/src/LabArchive.App/MainWindow.xaml.cs`
- `win/src/LabArchive.App/MainWindow.Preview.cs`
- `win/src/LabArchive.App/MainWindow.Edit.cs`
- `win/src/LabArchive.App/MainWindow.Specialist.cs`
- `win/src/LabArchive.App/MainWindow.Update.cs`
- `win/src/LabArchive.Core/Workbook.cs`
- `win/src/LabArchive.Core/OfficeDocument.cs`
- `win/src/LabArchive.Core/OriginalSave.cs`
- `win/src/LabArchive.Core/SourceStamp.cs`
- `win/src/LabArchive.Core/SpecialistFiles.cs`
- `win/src/LabArchive.Core/SpecialistFormats.cs`
- `win/src/LabArchive.Core/UpdateCheck.cs`

测试：

- `win/tests/LabArchive.Core.Tests/WorkbookTests.cs`
- `win/tests/LabArchive.Core.Tests/OfficeDocumentTests.cs`
- `win/tests/LabArchive.Core.Tests/OriginalSaveTests.cs`
- `win/tests/LabArchive.Core.Tests/SpecialistFormatsTests.cs`
- `win/tests/LabArchive.Core.Tests/UpdateCheckTests.cs`

发布：

- `win/build/publish.ps1`
- `win/version.props`
- `win/RELEASENOTES.md`
- `win/README.md`

## 最终完成判定

只有以下全部满足才能标记完成：

- [ ] Core 全量测试在最终代码上通过。
- [ ] App 最终代码构建 0 warning / 0 error。
- [ ] 排序、副本、默认应用、Explorer 显示均有真实证据。
- [ ] PDF、DOCX、PPTX、XLSX 预览均视觉确认。
- [ ] XLSX 多工作表编辑保存确认。
- [ ] Prism 预览、首行编辑、保存、备份、副本确认。
- [ ] FCS、WSP 对话框确认。
- [ ] ImageJ/Fiji 真实外部 round trip 确认。
- [ ] 真实联网更新检查确认。
- [ ] 临时诊断日志清理。
- [ ] README 和 0.3.0 release notes 更新。
- [ ] 0.3.0 zip 构建、解压、启动和 golden path 验证。
- [ ] 完成 prompt-to-artifact 审计，无未覆盖要求。
