namespace DH.Extensibility;

public sealed record ViewContribution(
    string ViewId,
    string Title,
    Func<IServiceProvider, object> CreateView
);

public sealed record CommandContribution(
    string CommandId,
    string Title,
    Func<IServiceProvider, CancellationToken, Task> ExecuteAsync
);
