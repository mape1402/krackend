using CrowCast.Akka.DependencyInjection;
using CrowCast.Backends;
using CrowCast.DependencyInjection;
using Krackend.Sagas.Orchestrations.Runtime.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using CrowCastGossip = Krackend.Sagas.Orchestrations.Runtime.Gossip.CrowCast.ServiceCollectionExtensions;
using RedisGossip = Krackend.Sagas.Orchestrations.Runtime.Gossip.Redis.ServiceCollectionExtensions;

namespace Krackend.Sagas.Orchestrations.Tests.Runtime;

public sealed class RuntimeReplicaProviderRegistrationTests
{
    [Fact]
    public void RedisThenCrowCastFailsFast()
    {
        var services = new ServiceCollection();
        var runtime = services.AddKrackendOrchestrationsRuntime();
        RedisGossip.AddRedisGossip(runtime, new ConfigurationBuilder().Build());

        var error = Assert.Throws<InvalidOperationException>(() =>
            CrowCastGossip.AddCrowCastGossip(runtime, options => options.ClusterName = "test", crowCast =>
            {
                crowCast.UseAkka(options => { options.HostName = "127.0.0.1"; options.Port = 0; });
                crowCast.UseStaticNodeDiscovery(new CrowCastEndpoint("127.0.0.1", 4053));
            }));

        Assert.Contains("Redis", error.Message);
        Assert.Contains("CrowCast", error.Message);
    }

    [Fact]
    public void CrowCastThenRedisFailsFast()
    {
        var services = new ServiceCollection();
        var runtime = services.AddKrackendOrchestrationsRuntime();
        CrowCastGossip.AddCrowCastGossip(runtime, options => options.ClusterName = "test", crowCast =>
        {
            crowCast.UseAkka(options => { options.HostName = "127.0.0.1"; options.Port = 0; });
            crowCast.UseStaticNodeDiscovery(new CrowCastEndpoint("127.0.0.1", 4053));
        });

        var error = Assert.Throws<InvalidOperationException>(() =>
            RedisGossip.AddRedisGossip(runtime, new ConfigurationBuilder().Build()));

        Assert.Contains("CrowCast", error.Message);
        Assert.Contains("Redis", error.Message);
    }
}
