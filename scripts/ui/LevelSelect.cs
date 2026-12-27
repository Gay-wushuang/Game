using Godot;
using System;
using System.Linq;

public partial class LevelSelect : Control
{
    private int _deleteSlot;
    private int _loadSlot;
    private ConfirmationDialog _deleteConfirm = null!;
    private ConfirmationDialog _loadConfirm = null!;
    private readonly Button[] _campaignOpen = new Button[StoryRun.SlotCount];
    private readonly Button[] _campaignCopy = new Button[StoryRun.SlotCount];
    private readonly Button[] _campaignDelete = new Button[StoryRun.SlotCount];
    private Button[] _battleLabels = null!;
    private Button[] _battleLoads = null!;
    private Button[] _battleDeletes = null!;
    private Button _abandon = null!;
    private Label _saveHint = null!;

    public override void _Ready()
    {
        var manager = GameSaveManager.Instance;
        _battleLabels = new Button[GameSaveManager.SlotCount];
        _battleLoads = new Button[GameSaveManager.SlotCount];
        _battleDeletes = new Button[GameSaveManager.SlotCount];
        GetNode<Control>("Bg").Hide();
        GetNode<Button>("%BackButton").Hide();
        for (var i = 1; i <= 5; i++) GetNode<Button>($"%Level{i}").Hide();

        var handlingBattleSave = manager.PendingSave != null;
        var layout = PeripheralLayout.Build(this, handlingBattleSave ? "对局存档" : "故事模式",
            handlingBattleSave ? "管理正在进行的战斗" : "星轨卡牌学院 · 故事档案", "story", "forest", Back);

        if (!handlingBattleSave) BuildCampaignCards(layout);
        _saveHint = GetNode<Label>("%SaveHint");
        _saveHint.Reparent(layout, false);
        _saveHint.HorizontalAlignment = HorizontalAlignment.Left;
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 16);
        layout.AddChild(row);

        _deleteConfirm = GetNode<ConfirmationDialog>("%DeleteConfirm");
        _loadConfirm = GetNode<ConfirmationDialog>("%LoadConfirm");
        PeripheralLayout.StyleDialog(_deleteConfirm, destructive: true);
        _loadConfirm.AddButton("自动保存后读取", false, "autosave");
        PeripheralLayout.StyleDialog(_loadConfirm, destructive: true);
        _deleteConfirm.Confirmed += ConfirmDelete; _loadConfirm.Confirmed += () => StartLoad(_loadSlot); _loadConfirm.CustomAction += action => { if (action == "autosave") AutoSaveThenLoad(); };
        for (var i = 0; i < GameSaveManager.SlotCount; i++)
        {
            var slot = i + 1;
            var card = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddChild(card);
            _battleLabels[i] = ReparentSlotButton($"Save{slot}", card);
            _battleLabels[i].FocusMode = FocusModeEnum.None;
            _battleLabels[i].MouseFilter = MouseFilterEnum.Ignore;
            _battleLabels[i].CustomMinimumSize = new Vector2(0, 108);
            var actions = new HBoxContainer();
            card.AddChild(actions);
            _battleLoads[i] = ReparentSlotButton($"Save{slot}Save", actions);
            _battleLoads[i].Pressed += () => RequestLoad(slot);
            _battleDeletes[i] = ReparentSlotButton($"Save{slot}Delete", actions, destructive: true);
            _battleDeletes[i].Pressed += () => RequestDelete(slot);
        }
        _abandon = GetNode<Button>("%AbandonButton");
        _abandon.Reparent(layout, false);
        _abandon.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
        AcademyStyle.Button(_abandon, destructive: true);
        _abandon.Pressed += Abandon;
        RefreshSlots();
    }

    private Button ReparentSlotButton(string name, Container parent, bool destructive = false)
    {
        var button = GetNode<Button>(name);
        button.Reparent(parent, false);
        button.UniqueNameInOwner = true;
        button.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        button.CustomMinimumSize = new Vector2(0, 58);
        button.FocusMode = FocusModeEnum.All;
        AcademyStyle.Button(button, destructive: destructive);
        return button;
    }

    private void BuildCampaignCards(VBoxContainer layout)
    {
        layout.AddChild(PeripheralLayout.Label("故事档案", 27, Colors.White));
        var row = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        row.AddThemeConstantOverride("separation", 16);
        layout.AddChild(row);
        var confirm = new ConfirmationDialog
        {
            Title = "删除故事档案", OkButtonText = "确定删除", CancelButtonText = "取消",
        };
        PeripheralLayout.StyleDialog(confirm, destructive: true);
        AddChild(confirm);
        var deleteSlot = 0;
        confirm.Confirmed += () =>
        {
            if (!StoryRun.DeleteSlot(deleteSlot)) SystemNotice.Instance.Show("故事档案删除失败");
            RefreshCampaignCards();
        };

        for (var i = 0; i < StoryRun.SlotCount; i++)
        {
            var slot = i + 1;
            var column = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            column.AddThemeConstantOverride("separation", 12);
            row.AddChild(column);
            var open = PeripheralLayout.Button($"Campaign{slot}", "", () =>
            {
                if (!StoryRun.OpenSlot(slot)) { SystemNotice.Instance.Show("故事档案无法打开"); return; }
                SceneRouter.Instance.GoTo(SceneRouter.Scenes.Map);
            });
            open.SizeFlagsVertical = SizeFlags.ExpandFill;
            column.AddChild(open);
            var face = new VBoxContainer
            {
                Name = "Contents", Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore,
            };
            face.AddThemeConstantOverride("separation", 16);
            open.AddChild(face);
            face.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect, margin: 14);
            var symbol = AcademyArt.Emblem("compass");
            symbol.Name = "Symbol";
            face.AddChild(symbol);
            var heading = PeripheralLayout.Label($"档案 {slot}", 28, new Color(1, .87f, .62f));
            heading.HorizontalAlignment = HorizontalAlignment.Center;
            face.AddChild(heading);
            var details = PeripheralLayout.Label("", 21, Colors.White);
            details.Name = "Progress";
            details.HorizontalAlignment = HorizontalAlignment.Center;
            face.AddChild(details);
            open.Owner = this;
            open.UniqueNameInOwner = true;
            _campaignOpen[i] = open;

            var actions = new HBoxContainer();
            column.AddChild(actions);
            var copy = PeripheralLayout.Button($"CopyCampaign{slot}", "复制", () =>
            {
                var empty = FirstEmptyCampaign();
                if (empty == 0 || !StoryRun.CopySlot(slot, empty))
                    SystemNotice.Instance.Show("没有可用的空档案，或档案无法读取");
                else
                    SystemNotice.Instance.Show($"已复制到故事档案 {empty}");
                RefreshCampaignCards();
            });
            copy.TooltipText = "复制到第一个空故事档案";
            copy.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            actions.AddChild(copy);
            _campaignCopy[i] = copy;
            var delete = PeripheralLayout.Button($"DeleteCampaign{slot}", "删除", () =>
            {
                deleteSlot = slot;
                confirm.DialogText = $"确定删除故事档案 {slot}？此档案的关卡进度和首通奖励将被移除。";
                confirm.PopupCentered();
            }, destructive: true);
            delete.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            actions.AddChild(delete);
            _campaignDelete[i] = delete;
        }
        RefreshCampaignCards();
    }

    private static int FirstEmptyCampaign() => Enumerable.Range(1, StoryRun.SlotCount)
        .FirstOrDefault(slot => !StoryRun.HasSlotFile(slot));

    private void RefreshCampaignCards()
    {
        var empty = FirstEmptyCampaign();
        for (var i = 0; i < StoryRun.SlotCount; i++)
        {
            var slot = i + 1;
            var occupied = StoryRun.HasSlotFile(slot);
            var save = StoryRun.ReadSlot(slot);
            var stage = StoryRun.FindStage(save?.LastStage ?? 0);
            var progress = save == null ? (occupied ? "档案损坏" : "新建故事档案") :
                $"继续 · {save.ClearedStages.Count}/{StoryRun.Stages.Count} 关\n{stage?.Name ?? "森林入口"}\n" +
                $"功勋 {save.Merit} · {(long)TimeSpan.FromSeconds(Math.Clamp(save.PlayedSeconds, 0, 3_155_760_000L)).TotalMinutes} 分钟\n{save.SavedAt:yyyy-MM-dd HH:mm}";
            _campaignOpen[i].GetNode<Label>("Contents/Progress").Text = progress;
            _campaignOpen[i].GetNode<TextureRect>("Contents/Symbol").Texture = AcademyArt.Icon(save == null ? "compass" : "story");
            _campaignOpen[i].AccessibilityName = $"档案 {slot}　{progress}";
            _campaignOpen[i].Disabled = occupied && save == null;
            _campaignCopy[i].Disabled = save == null || empty == 0;
            _campaignDelete[i].Disabled = !occupied;
        }
    }

    private void RefreshSlots()
    {
        var manager = GameSaveManager.Instance;
        for (var i = 0; i < GameSaveManager.SlotCount; i++)
        {
            var slot = i + 1;
            _battleLabels[i].Text = $"对局 {slot}\n{manager.Describe(slot)}";
            _battleLoads[i].Text = "读取";
            _battleLoads[i].Disabled = !manager.HasReadableSave(slot) || manager.SavingBecauseFull;
            _battleDeletes[i].Text = manager.SavingBecauseFull ? "覆盖" : "删除";
            _battleDeletes[i].Disabled = !manager.HasSave(slot) ||
                (manager.SavingBecauseFull && manager.PendingLoadAfterSave == slot);
        }
        _abandon.Visible = manager.SavingBecauseFull;
        _saveHint.Text = manager.SavingBecauseFull ? "对局存档已满。选择一个旧存档覆盖，或放弃本局。" : "战斗快照 · 读取或删除已保存的对局";
    }
    private void RequestLoad(int slot)
    {
        if (!GameSaveManager.Instance.HasReadableSave(slot)) return; _loadSlot = slot;
        if (GameSaveManager.Instance.PendingSave == null) { StartLoad(slot); return; }
        _loadConfirm.DialogText = "读取存档会离开当前对局。\n“放弃并读取”不会保存当前进度；“自动保存后读取”会先保存当前对局。"; _loadConfirm.PopupCentered();
    }
    private void AutoSaveThenLoad()
    {
        _loadConfirm.Hide(); var manager = GameSaveManager.Instance; if (manager.PendingSave == null) { StartLoad(_loadSlot); return; } var empty = manager.FirstEmptySlot();
        if (empty > 0)
        {
            if (!manager.Write(empty, manager.PendingSave)) { SystemNotice.Instance.Show("保存当前对局失败，现有存档已保留"); return; }
            manager.PendingSave = null;
            StartLoad(_loadSlot);
            return;
        }
        manager.PendingLoadAfterSave = _loadSlot; manager.SavingBecauseFull = true; RefreshSlots();
        SystemNotice.Instance.Show("存档已满，请选择另一个存档覆盖");
    }
    private void RequestDelete(int slot)
    {
        var manager = GameSaveManager.Instance;
        if (!manager.HasSave(slot) || (manager.SavingBecauseFull && manager.PendingLoadAfterSave == slot)) return;
        _deleteSlot = slot;
        _deleteConfirm.DialogText = manager.SavingBecauseFull
            ? $"确定将当前对局保存到存档 {slot}？保存成功后，原对局将被替换。"
            : $"确定删除存档 {slot}？此对局将无法恢复。";
        _deleteConfirm.PopupCentered();
    }
    private void ConfirmDelete()
    {
        var manager = GameSaveManager.Instance;
        if (manager.SavingBecauseFull && manager.PendingSave != null)
        {
            if (!manager.Write(_deleteSlot, manager.PendingSave)) { SystemNotice.Instance.Show("保存当前对局失败，现有存档已保留"); return; }
            manager.PendingSave = null;
            manager.SavingBecauseFull = false;
            var target = manager.PendingLoadAfterSave;
            manager.PendingLoadAfterSave = 0;
            if (target > 0) StartLoad(target);
            else SceneRouter.Instance.ReturnTo(SceneRouter.Scenes.MainMenu);
            return;
        }
        if (!manager.Delete(_deleteSlot)) { SystemNotice.Instance.Show("删除失败，存档已保留"); return; }
        RefreshSlots(); SystemNotice.Instance.Show($"存档 {_deleteSlot} 已删除");
    }
    private void StartLoad(int slot)
    {
        var manager = GameSaveManager.Instance;
        if (!manager.HasReadableSave(slot)) { SystemNotice.Instance.Show("此对局存档无法读取"); return; }
        manager.PendingSave = null;
        manager.SavingBecauseFull = false;
        manager.PendingLoadAfterSave = 0;
        manager.ResumePendingSave = false;
        manager.PendingLoadSlot = slot;
        SceneRouter.Instance.LoadAndEnter(SceneRouter.Scenes.Battle);
    }

    private void Back()
    {
        var manager = GameSaveManager.Instance;
        manager.SavingBecauseFull = false;
        manager.PendingLoadAfterSave = 0;
        manager.ResumePendingSave = manager.PendingSave != null;
        SceneRouter.Instance.Back();
    }

    private static void Abandon()
    {
        var manager = GameSaveManager.Instance;
        manager.PendingSave = null;
        manager.SavingBecauseFull = false;
        manager.PendingLoadAfterSave = 0;
        manager.ResumePendingSave = false;
        SceneRouter.Instance.ReturnTo(SceneRouter.Scenes.MainMenu);
    }
}
