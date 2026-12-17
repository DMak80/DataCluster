using DataCluster.Shared.Core.DI;

namespace DataCluster.Shared.Core.Contexts;

public interface IServiceProviderHelper
{
    bool IsGlobal(IServiceProvider sp);
}

[InjectAsSingleton]
public class ServiceProviderHelper(IServiceProvider serviceProvider) : IServiceProviderHelper
{
    public bool IsGlobal(IServiceProvider sp)
        => sp == serviceProvider;
}
