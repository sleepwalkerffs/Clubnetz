namespace Bookennis.Client.Components.Shared;

/// <summary>Cascaded to a <see cref="SectionCard"/> the user can pin: the card then shows the pin in its header.</summary>
public sealed record CardPin(bool IsPinned, Func<Task> Toggle);
