# 实验档案项目接手入口

本文件只导航科研工作站规划及相关开发。处理用户临时问题、旧版本维护或独立任务时，以当前任务为准。

1. 先读 [实时看板](docs/workstation/STATUS.md) 和 [上次交接](docs/workstation/HANDOFF.md)，从仓库根执行 `python3 docs/workstation/check.py`。如失败，先比对任务原表与证据，不要把过期看板当现状。
2. 读 [规划书](docs/workstation/PLAN.md) 第 01、06–12、29 节及任务对应的模块页。核对 `git status --short --branch` 与未跟踪文件，保留进行中的工作。源码快照检查只在需要对比立项日时使用 `--baseline`。
3. 修改前先给简洁可行方案，既定方向给出实施明细再动手。说明涉及的模块、接口、测试及撤回办法。没有明确授权时不发布、不覆盖用户实验原件、不清理他人工作区。
4. 域内改动只经公开端口对外提供能力。公共协议、迁移、引擎及默认写入策略变更先记录兼容方案。用隔离夹具验证联动、撤销、重开和未受影响对象。
5. 停工前按 [模板](docs/workstation/TEMPLATES.md) 记录结果和下一动作，更新 [tasks.json](docs/workstation/tasks.json) 与 HANDOFF.md。运行 `python3 docs/workstation/check.py --sync`，再运行无参数检查。不要把旧版能力、模拟器或演示录屏当成新工作台验收。

PDF 是带日期的初版快照。任务原表和实际验收证据优先。文档校验不会执行应用测试。
