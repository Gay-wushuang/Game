using Godot;

public partial class LoadingRing : Control
{
    public float Progress { get; private set; } = 0f;

    private readonly ProgressBar _meter = new()
    {
        ShowPercentage = false, MaxValue = 1, Step = .001,
        CustomMinimumSize = new Vector2(224, 16), MouseFilter = MouseFilterEnum.Ignore
    };

    public void AttachMeter(Container content)
    {
        AcademyArt.StyleMeter(_meter, "load");
        content.AddChild(_meter);
    }

    public void SetProgress(float value)
    {
        Progress = Mathf.Clamp(value, 0f, 1f);
        _meter.Value = Progress;
    }
}
