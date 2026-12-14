# 立项日复验记录

2026-12-14，macOS 27.2.1 arm64，Swift 6.4，.NET SDK 8.0.428。Git main / c0ee3e87c45be45500082f1d0c4c0ff4e912d3d0，另有两处本地 Swift 变更和 29 个未跟踪的原型文件。复验使用独立临时副本，记录中的 $TMP 统一替代本次路径。只使用自动生成的测试数据和项目夹具。

| 文件 | 核对结论 |
|---|---|
| baseline.json | mac、qa、win、fixtures、.github 中 122 个已纳入或未忽略源文件的 SHA-256。不是恢复副本。仅比较列出文件，另用 Git 检查新增路径 |
| mac.txt | 构建输入、签名与构建通过，两套自检退出码均为 2，后续未执行的断言未验 |
| room.txt | RoomQA 本地构建通过，未运行 UI 自动化或新版工作台 |
| compare.txt | 单独解出 Git HEAD 的 mac、qa、fixtures 构建，在相同独立临时目录复跑两版，失败位置相同 |
| probe.swift.txt、probe.txt | 不经过业务代码的最小探针与运行结果。普通写读成功，文件协调回调未进，命名板写入 false。现象指向执行环境，尚不构成归因 |
| dotnet.txt | 首次解决方案并行测试出现 MSB1025 与管道权限错误，已中止。改用单节点单测试项目离线重跑，55 通过。未覆盖 WinUI |
| S1.json | SciPy 1.13.1 独立算得的两个参考输出，未用新产品运行。两侧各 3 个样本，双侧等方差，先 B 后 C |

## 如何复验

经典版和原型命令见 PLAN.md 第 31 节。比较 HEAD 用独立目录，不要切换或覆盖当前工作树。首次使用需准备依赖。下列 .NET 命令依赖已还原的测试项目与可用 SDK。

```sh
git rev-parse HEAD
git status --short --branch
python3 docs/workstation/check.py --baseline
tmp=$(mktemp -d)
mkdir "$tmp/head"
git archive c0ee3e8 mac qa fixtures | tar -xf - -C "$tmp/head"
(cd "$tmp/head" && python3 qa/build-mac-candidate.py --output "$tmp/Head.app")
TMPDIR="$tmp/" "$tmp/Head.app/Contents/MacOS/LabArchive" --folder-self-test
"$tmp/Head.app/Contents/MacOS/LabArchive" --preview-copy-self-test "$tmp/head/fixtures"
(cd win && dotnet test tests/LabArchive.Core.Tests/LabArchive.Core.Tests.csproj --no-restore --nologo -m:1 -p:UseSharedCompilation=false -nodeReuse:false)
```

独立 Mac 探针只使用专门命名的剪贴板和随机临时文件。将其退出码与实际输出一同查看，不能把探针本身运行完当作两项通过。

```sh
tmp=$(mktemp -d)
cp docs/workstation/evidence/probe.swift.txt "$tmp/probe.swift"
unzip -p 'fixtures/复制预览.pptx' ppt/media/image1.png > "$tmp/one.png"
swiftc "$tmp/probe.swift" -o "$tmp/probe"
"$tmp/probe" "$tmp" "$tmp/one.png"
```

如普通桌面会话也失败，按失败位置创建修复卡，分别检查 mac/OriginalSave.swift 和 mac/SlideClickPreview.swift。若普通桌面通过，附系统、入口、样本摘要与完整输出，记录执行环境差异。历史根目录日志及旧版截图均不能取代本轮复验。
