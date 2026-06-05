using System.Windows.Media;

namespace JarvisLite.App.ViewModels;

public sealed class CommandRowVm
{
    public required string Time { get; init; }
    public required string Intent { get; init; }
    public required string Outcome { get; init; }
    public required Brush StatusBrush { get; init; }
}

public sealed class WindowRowVm
{
    public required string KindLabel { get; init; }
    public required Brush KindBrush { get; init; }
    public required string Project { get; init; }
    public required string Title { get; init; }
    public required long Handle { get; init; }
}

public sealed class ProjectRowVm
{
    public required string DisplayName { get; init; }
    public required string Folder { get; init; }
    public required string Key { get; init; }
}

public sealed class MicRowVm
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Tags { get; init; }
    public required bool IsSelected { get; init; }
    public required Brush NameBrush { get; init; }
}

public sealed class CaptureRowVm
{
    public required string Time { get; init; }
    public required string Type { get; init; }
    public required string Text { get; init; }
    public required Brush TypeBrush { get; init; }
}
