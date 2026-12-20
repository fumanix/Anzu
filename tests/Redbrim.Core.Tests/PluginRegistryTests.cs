using Anzu.Plugins;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class PluginRegistryTests
{
    private sealed class Stub(string keyword,Func<CancellationToken,Task<PluginResult>> invoke) : ICommandPlugin
    {
        public string Keyword => keyword;
        public string Name => keyword;
        public string Description => "";
        public Task<PluginResult> QueryAsync(string argument,CancellationToken token)=>invoke(token);
    }

    private static PluginSlot Sample(Func<CancellationToken,Task<PluginResult>> operation) =>
        new("demo","测试","demo text",()=>new Stub("demo",operation));

    [Theory]
    [InlineData("demo",null)]
    [InlineData("demolition word",null)]
    [InlineData("foo demo word",null)]
    [InlineData("demo " ,"")]
    [InlineData(" DEMO    hello ","hello")]
    [InlineData("demo　中文","中文")]
    public void RequiresACompleteKeywordAndSeparator(string raw,string? expected)
    {
        var slot=Sample(_=>throw new Exception());
        var registry=new PluginRegistry([slot],_=>true);
        var match=registry.Match(raw,out var argument);
        Assert.Equal(expected,match==null? null:argument);
        Assert.False(slot.IsLoaded);
    }

    [Fact]
    public async Task DisabledCommandReservesItsInputWithoutLoading()
    {
        var slot=Sample(_=>throw new Exception());
        var registry=new PluginRegistry([slot],_=>false);
        Assert.Same(slot,registry.Match("demo content",out var text));
        Assert.Contains("已关闭",(await registry.QueryAsync(slot,text,default)).Message);
        Assert.False(slot.IsLoaded);
    }

    [Fact]
    public async Task ExceptionsAndMissingAssembliesAreContained()
    {
        var broken=new PluginSlot("broken","broken","",()=>throw new FileNotFoundException("secret"));
        var good=Sample(_=>Task.FromResult(new PluginResult([],"ok")));
        var registry=new PluginRegistry([broken,good],_=>true);
        var failed=await registry.QueryAsync(broken,"",default);
        Assert.Contains("暂不可用",failed.Message);
        Assert.DoesNotContain("secret",failed.Message);
        Assert.Equal("ok",(await registry.QueryAsync(good,"",default)).Message);
        Assert.Throws<ArgumentException>(()=>new PluginRegistry([good,good],_=>true));
    }

    [Fact]
    public async Task CancellationStopsWaitingEvenWhenProviderIgnoresIt()
    {
        var response=new TaskCompletionSource<PluginResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var slot=Sample(_=>response.Task);
        using var cancel=new CancellationTokenSource();
        var pending=new PluginRegistry([slot],_=>true).QueryAsync(slot,"",cancel.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(1)));
        response.TrySetResult(new([]));
    }

    [Fact]
    public async Task UnsafeOrAmbiguousActionsAreRejected()
    {
        PluginAction copy=new("copy","",CopyText:"1");
        PluginAction force=new("force","",_=>Task.FromResult(new PluginResult([])),PluginShortcut.Force);
        PluginAction web=new("web","",Web:new Uri("https://example.org"));
        foreach (PluginAction[] actions in new[] { new[]{copy,force}, new[]{force with {Confirmation="?"}}, new[]{web} })
        {
            var slot=Sample(_=>Task.FromResult(new PluginResult([new("id","row","",actions)])));
            var result=await new PluginRegistry([slot],_=>true).QueryAsync(slot,"",default);
            Assert.Empty(result.Items);
            Assert.Contains("暂不可用",result.Message);
        }
    }
}
