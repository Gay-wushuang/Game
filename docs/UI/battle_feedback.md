# 战斗结算反馈

在 Godot 的文件系统里打开 `res://data/battle_feedback.tres`。在检查器里展开「结果与轨迹」「中央翻牌」「状态」可以调整整场表现。只改某一类牌或某一张牌时，把对应条目写入「样式覆盖」里的 `styles` 字典。修改后保存资源、重开场景进行验证。

## 先做一次小改动

假设想让所有百分比治疗呈现更明显的回升感，同时让 TA-003 的绿字多留片刻。在现有 `styles` 字典中加入下面两项，保留其他条目。编辑文本时按 Godot 字典语法用逗号分隔相邻条目。

```gdscript
"rule:HEAL_PERCENT:Heal": {
    "accent": Color(0.35, 1, 0.78, 1),
    "burst": "Heal",
    "travel": Vector2(-8, 28),
    "arrival_curve": SubResource("Curve_enter")
},
"card:TA-003:Heal": {"duration": 1.35, "fade_start": 0.8}
```

选择生命 25、上限 150 的英雄。预览仍是 25 → 48。二次确认后，只有实际回复的 23 点用上述颜色和曲线显示，扣费、其他卡牌、临时状态和战斗日志保持原有来源。若英雄已经满血，日志说明满血，不生成虚假的回复数字。

已有配置里的 `rule:TRUE_DAMAGE:Damage` 和 `card:TA-015:Damage` 示范了同一用法。真伤使用暖金色交叉切痕，TA-015 另将停留总时长改为 1.12 秒。

## 匹配与覆盖

每条反馈从默认值开始，按表格从上到下合并。后面的条目只替换自己填写的字段。键名和规则编号区分大小写，牌名翻译不会影响匹配。

| 范围 | 键示例 | 影响 |
| --- | --- | --- |
| 反馈类型 | `kind:Damage` | 所有伤害反馈的基础样式 |
| 具体事件 | `event:hp`、`event:shield`、`event:card_play` | 对应的数值提示或翻牌 |
| 持续状态 | `status:flame_marks` | 只影响公开状态标识，和事件分开匹配 |
| 规则 | `rule:TRUE_DAMAGE` | 所有使用该 `handler_key` 的牌 |
| 规则与类型 | `rule:TRUE_DAMAGE:Damage` | 该规则的伤害，保留原来的扣费表现 |
| 单张牌 | `card:TA-015` | 本牌所有公开结果 |
| 单张牌与类型 | `card:TA-015:Damage` | 本牌的伤害 |

`kind`、`glyph` 和 `burst` 共用反馈类型。可选 `Damage`、`Heal`、`Shield`、`Buff`、`Debuff`、`Control`、`Cancel`、`Defeat`、`Deploy`、`Draw`、`Discard`、`Energy`、`Revive`、`Summon` 和 `Trigger`。例如 `glyph = Shield` 使用盾徽，`burst = Cancel` 使用交叉切痕。只想留下字条时将 `burst_seconds` 设为 0。

| 字段 | 默认值或范围 | 说明 |
| --- | --- | --- |
| `enabled` | true | 关闭对应演出，不中止结算 |
| `duration` | 0.3–3 秒 | 包含进出场的总时长，普通提示默认 1.04 秒 |
| `arrival`、`fade_start` | 0.11、0.76 | 提示条入场结束与淡出开始的时间比例 |
| `accent` | Godot Color | 结果图标底色与粒子颜色 |
| `scale` | 0.65–1.2 | 调整提示条、冲击图形或翻牌的比例 |
| `travel` | Godot Vector2 | 提示条横向起始偏移与纵向飘动距离。中央翻牌使用额外起点偏移 |
| `glyph`、`burst`、`burst_seconds` | 类型名、类型名、0–1 秒 | 图标、冲击图形和图形的持续时间 |
| `arrival_curve`、`spread_curve` | Godot Curve | 提示条入场进度与冲击扩散进度 |
| `priority` | −100 到 100 | 越大越优先保留 |
| `label` | 状态专用 | 可包含 `{value}`，替换为实际层数、显示数值或剩余时间 |

曲线采用 0 到 1 的归一化时间。检查器里可以拖动控制点和切线。资源中 `Curve_enter` 默认同时供入场和普攻墨线使用。只希望修改其中之一时，先将目标曲线设为唯一资源。缺少有效曲线时使用内置插值。基础 `strike_seconds` 控制普攻墨线时长，默认 0.34 秒。

中央翻牌取 `event:card_play` 和来源牌的 `Trigger` 覆盖，用 `duration`、`scale`、`travel` 和 `enabled`。默认 0.47 秒内依次入场、翻正、停留、淡出，简化模式直接亮牌，保持相同时长。全局 `play_transition`、`open_transition`、`play_travel`、`play_rotation` 控制插值和起始姿态。修改中央翻牌时长也会改变玩家等待这段演出的时间，牌的结算顺序不变。

抽牌和伤害响应需要同步返回给 Lua，只有公开后才允许 `RevealResponse` 在左侧独立翻开。用 `event:response` 控制时长和字条，用 `response_flip_seconds`、`response_scale` 控制小卡。重入同一张尚在演出的响应牌时只保留一次翻面。设置中的「简化牌效动画」省略冲击线、翻转、飘动和粒子，保留公开的正面、数值、状态和淡出。

## 状态与空间

`UnitSlot.Status.cs` 只读取公开白名单。英雄资源的 `public_skill_status` 用来命名已生效的公开状态，例如「血价」。留空时隐藏敌方技能计时。敌方经验、完整技能、冷却、未翻开的伏牌和未知运行时键不会显示。示例中让沉默排在护盾前，灼印显示层数。

```gdscript
"status:silence": {"priority": 50, "glyph": "Control"},
"status:shield": {"priority": 40},
"status:flame_marks": {"accent": Color(1, 0.57, 0.33, 1), "label": "灼印 {value}层"}
```

- `max_marks` 和 `max_notices` 各限制为 1 到 3。标识满时用 `+N` 收起其余状态，悬停画格可读完整说明。同一目标的短时提示优先保留高优先级结果，同级先替换最早的一项。
- `mark_font_size` 控制状态字号，`show_marks` 控制是否显示标识。打开战况、选目标、部署、动作演出或该单位仍有弹字时收起标识。
- 短时结果在存活单位移动时跟随其画格。击破后保留最后落点。全局资源变化在中缝横排。冲击线与碎片始终在文字下方，所有视觉节点忽略鼠标输入。
- 可配置的数值事件有 `hp`、`attack`、`shield`、`star`、`vulnerability`、`extra_attacks`、`grudge`、`flame_marks`、`charge_stacks`、`cicada`、`silence`、`link`、`stealth`、`rest_no_attack`、`retaliation_immune`、`taunt`、`skill`、`deploy`、`ap`、`hand`、`cancel`。持续状态的完整清单在 `ReadStatusMarks` 中。

## 接入新牌或新状态

新牌如果改变已有公开数值，沿用 `CaptureEffects` 和 `ShowEffects` 即可。规则的命中、伤害、抽牌、消耗和随机选择仍由战斗系统决定。效果层只比较同一单位实例的结算前后值。嵌套响应已展示的变化会从外层差值中扣除。

若新增一种独立的公开结果，可在结算成功后发布一次。以下示例假设规则刚确认驱散了若干层效果，并已拿到目标画格和已公开的来源牌。

```csharp
if (removedLayers > 0)
    _cardNotices.Publish(new(targetSlot, BattleFeedback.Kind.Buff,
        $"驱散 {removedLayers} 层", "cleanse"), card);
```

随后给 `event:cleanse` 添加样式。已由快照产生的结果无需再手动发布。传入 `null` 目标会沿中缝显示。观察已显示的公开事件可以订阅 `BattleFeedback.Published`。退出时移除订阅。配置不执行脚本，也不能读取任意运行时字段。

持续状态需要在 `ReadStatusMarks` 白名单加入一项，例如下面的己方专注状态。决定是否公开、是否只允许己方查看的检查应放在读取数值之前。

```csharp
if (!Enemy) Timed("focus", Effect.Buff, "专注", stats.GetValueOrDefault("focus_turns"));
```

为 `status:focus` 配置标签、优先级和颜色。运行时修改同一资源字典后可调用 `RefreshStyles()` 使后续事件重新读取样式，再刷新目标画格。已播放的提示沿用入场时解析的参数。

## 验证

- `res://tests/feedback_profile_smoke.tscn` 检查曲线、覆盖层级、单牌时长、隐藏伏牌、简化翻面、嵌套伤害和 AP 去重、状态条避让。
- `res://tests/p1_feedback_smoke.tscn` 通过真实手牌和目标按钮检查预览、翻牌、攻击与易伤、标识恢复、到期和重置。带渲染时截图位于 `outputs/p1_ui`，加 `--fixed-fps 30 -- --p1-frames` 录制连续帧。
- `res://tests/card_play_p0_smoke.tscn` 验证出牌规则、费用、选牌和数值。重开或读档通过 `Clear()` 清理旧演出，全部退场后 `ActiveCount` 应为 0，处理循环停止。
