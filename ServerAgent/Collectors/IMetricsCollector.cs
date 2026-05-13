namespace ServerAgent.Collectors;

public interface IMetricsCollector<T>
{
    Task<T> CollectAsync(CancellationToken cancellationToken = default);
}
