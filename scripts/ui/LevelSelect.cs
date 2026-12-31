using Godot;

public partial class LevelSelect : Control
{
    private int _deleteSlot;
    private int _loadSlot;
    private ConfirmationDialog _deleteConfirm = null!;
    private ConfirmationDialog _loadConfirm = null!;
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

        var layout = PeripheralLayout.Build(this, "对局存档", "读取或管理已保存的训练对局",
            "deck", "training", Back);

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

    private void RefreshSlots()
    {
        var manager = GameSaveManager.Instance;
        for (var i = 0; i < GameSaveManager.SlotCount; i++)
        {
            var slot = i + 1;
            _battleLabels[i].Text = $"对局 {slot}\n{manager.Describe(slot)}";
            _battleLoads[i].Text = "读取";
            _battleLoads[i].Disabled = !manager.CanResume(slot) || manager.SavingBecauseFull;
            _battleDeletes[i].Text = manager.SavingBecauseFull ? "覆盖" : "删除";
            _battleDeletes[i].Disabled = !manager.HasSave(slot) ||
                (manager.SavingBecauseFull && manager.PendingLoadAfterSave == slot);
        }
        _abandon.Visible = manager.SavingBecauseFull;
        _saveHint.Text = manager.SavingBecauseFull ? "对局存档已满。选择一个旧存档覆盖，或放弃本局。" : "战斗快照 · 读取或删除已保存的对局";
    }
    private void RequestLoad(int slot)
    {
        if (!GameSaveManager.Instance.CanResume(slot)) return;
        _loadSlot = slot;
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
        if (!manager.CanResume(slot)) { SystemNotice.Instance.Show("此对局存档无法继续"); return; }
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
