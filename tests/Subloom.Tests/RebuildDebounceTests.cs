using Subloom.Server.Background;
using Xunit;

namespace Subloom.Tests;

public class RebuildDebounceTests
{
    [Fact]
    public void OnlyChangedProfilesRestartTheirFiveSecondWait()
    {
        var debounce = new RebuildDebounce();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var pending = new Dictionary<Guid, int> { [a] = 1, [b] = 1 };
        Assert.Empty(debounce.Ready(pending, 0));
        pending[a]++;
        Assert.Empty(debounce.Ready(pending, 4000));
        Assert.Equal(b, Assert.Single(debounce.Ready(pending, 5000)));
        pending.Remove(b);
        Assert.Empty(debounce.Ready(pending, 8999));
        Assert.Equal(a, Assert.Single(debounce.Ready(pending, 9000)));
        Assert.Empty(debounce.Ready([], 10000));
        Assert.Empty(debounce.Ready(pending, 11000));
    }
}
