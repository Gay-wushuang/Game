# Assets 目录约定

运行时与参考素材按用途分层，文件名统一使用小写 ASCII、数字和下划线。

```text
assets/
├─ art/
│  └─ cards/<去掉 card_ 的 ID>/
│     ├─ illustration.png       # 运行时插图
│     ├─ frame.png              # 运行时无文字、无星级卡框
│     ├─ star_unit.png          # 运行时单枚星标素材
│     ├─ title.png              # 独立的中文卡名字形
│     └─ reference/             # 不直接用于正式游戏显示的中间稿与成品参考
├─ audio/
│  ├─ bgm/
│  └─ sfx/
├─ fonts/
└─ ui/
```

## 锦囊卡面

60 张锦囊各有独立插画、卡框、星标和卡名图层。四层都保留 192×244 画布。卡名与 `templates/title_names.tres` 的记录一致时使用原字形，改名或切换译文时显示动态文本。`templates/ap.png` 固定显示 AP，程序从 `templates/digits.png` 选取下方的纯白数字或 X。费用变化只更新数值。星标数量取自稀有度。

## 《暴力手段》

- `art/cards/violent_means/illustration.png`：192×244 运行时插图。
- `art/cards/violent_means/frame.png`：192×244 运行时基础卡框。
- `art/cards/violent_means/star_unit.png`：单枚星标来源，由程序按稀有度重复。
- `art/cards/violent_means/reference/composite_reference.png`：旧数值成品参考，不直接投入运行时。
- `art/cards/violent_means/reference/frame_with_text_reference.png`：带文字中间稿。
- `art/cards/violent_means/reference/frame_with_stars_reference.png`：带星标中间稿。

## 《妙手回春》

- `art/cards/miracle_heal/illustration.png` 保留原稿人物，掌心和胸前的魂光改为紫色。旧版绿光仍保存在参考图中。
- `art/cards/miracle_heal/frame.png`：192×244 运行时基础卡框。
- `art/cards/miracle_heal/star_unit.png`：单枚星标来源；正式稀有度为 1。
- `art/cards/miracle_heal/reference/composite_reference.png`：AP 1、一星成品参考。

Godot 生成的 `.import` 与 `.godot/` 内容不应提交 Git。
