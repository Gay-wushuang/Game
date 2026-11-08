# Work Order F：只读盘点与实施记录

## 现有场景和调用

| 类别 | 位置 | 调用与行为 | 范围 |
|---|---|---|---|
| 系统提示 / 操作反馈 | `scenes/components/system_notice.tscn`，`scripts/ui/SystemNotice.cs` | `SystemNotice` 自动加载；关卡选择、地图、备战、加载错误及训练场保存调用 `Show`；点击遮罩或 ESC 关闭 | F |
| 删除存档确认 | `scenes/level_select.tscn` 的 `DeleteConfirm`；`scripts/ui/LevelSelect.cs` | 仅已有存档可打开；确认删除、取消由原生对话框处理；删除完成调用系统提示 | F（嵌入关卡场景） |
| 读取存档确认 | 同场景的 `LoadConfirm` | 对局有待保存进度时打开；放弃并读取、自动保存后读取、取消三个分支 | F（嵌入关卡场景） |
| 加载 | `scenes/loading_ui.tscn`，`LoadingUi.cs`，`LoadingRing.cs` | `SceneRouter.LoadAndEnter` 进入；显示资源加载进度后转场 | F |
| Tooltip | 引擎内建提示；`player_bar.tscn`、`PrepareUi.cs`、`TrainingArena.cs`、`CardTile.cs`、`UnitSlot.cs` | 悬停显示；随对应控件提供文本 | 分属页面、战斗与卡牌组件，未做全局改动 |
| 战斗弹窗 | `training_arena.tscn` 和 `TrainingArena.cs` | 英雄包、牌堆、日志、设置、测试编辑、技能、升星、卡牌选择 | B |
| 卡牌详情 | `TrainingArena.ShowCardDetail` 调用 `RightSidebar.ShowCard` | 关闭牌堆并在战斗右侧栏显示；不是独立弹层 | B/C |
| 被动战门展开 | `PassiveGate.cs` 的 `PopupPanel` | 战斗中展开伏牌 | B |

未发现独立的奖励展示、通用通知列表、独立卡牌详情弹层或专门的取消确认场景；不创建虚构功能。系统错误中有加载失败提示调用，但加载失败路径是否能到达该调用未验证。

## 本次变更与限制

系统提示采用深色半透明面板、银灰边框和赤晶强调，消息允许换行；保留原有点击及 ESC 行为。加载进度环改用中心锚点。两种存档确认框尚未完成视觉统一。没有改动战斗反馈、卡牌组件及业务逻辑。

`dotnet build .\\法则演进.csproj -warnaserror`：成功，0 警告，0 错误。运行截图、实际交互及训练场冒烟仍待 Godot .NET 可执行程序验证；编译不能证明视觉或交互正确。
