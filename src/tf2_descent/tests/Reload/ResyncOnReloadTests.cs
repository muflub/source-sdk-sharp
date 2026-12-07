extern alias client;

using TF2.Descent.Shared;
using Xunit;

using ClientEngine = client::SourceSharp.Abi.RecordingEngine;
using ClientLog = client::SourceSharp.Abi.RecordingLog;
using ReloadReader = client::SourceSharp.Client.ReloadReader;
using ReloadWriter = client::SourceSharp.Client.ReloadWriter;
using ResyncOnReload = client::TF2.Descent.Client.Reload.ResyncOnReload;

namespace TF2.Descent.Tests.Reload;

/// <summary>The reloaded client asks the server for every view again (plan_descent_logic L35).</summary>
public sealed class ResyncOnReloadTests
{
    [Fact]
    public void A_reloaded_client_asks_the_server_for_its_views()
    {
        var engine = ClientEngine.Default();
        engine.Returns("Networking.SendServerMessage", true);
        var ask = new ResyncOnReload(engine, new ClientLog());

        var saved = new ReloadWriter();
        ask.Save(saved);
        Assert.NotEmpty(saved.ToArray());   // an empty section is never restored, so it would never ask
        ask.Restore(new ReloadReader(saved.ToArray()));

        Assert.True(ask.Asked);
        Assert.Equal(ResyncMessage.Key, (engine.Last("Networking.SendServerMessage") ?? default).ArgAs<string>(0));
    }
}
