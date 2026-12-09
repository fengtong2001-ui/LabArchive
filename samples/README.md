# 2.0 场景样例

`scene.json` 是一份 2.0 台面文档，字段、枚举和坐标约定见
[`win/src/LabArchive.Scene/README.md`](../win/src/LabArchive.Scene/README.md)。

- `schemaVersion` 为 1。
- 包含 3 个文件夹堆、5 张纸、1 个墙面资料架和 1 个半开抽屉。
- 文件夹与纸张由 `DeskLayout.Create` 确定性排布；资料架和抽屉是手工添加的道具。
- 测试项目通过链接把该文件复制到输出目录的 `samples/scene.json`。

```csharp
using LabArchive.Scene;

SceneDocument document = SceneSerializer.Load("samples/scene.json");
SceneHit? hit = SceneHitTester.HitTest(document, new Vec2(1280, 800));
```
