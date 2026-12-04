namespace Wpflow.Core.Tests;

public class RetentionPoolTests
{
    [Fact]
    public void A_held_element_is_taken_back_only_once()
    {
        var pool = new RetentionPool<string>(3);

        Assert.Null(pool.Add("a", "A"));

        Assert.True(pool.Contains("a"));
        Assert.Equal("A", pool.Take("a"));
        Assert.False(pool.Contains("a"));
        Assert.Null(pool.Take("a"));
        Assert.Equal(0, pool.Count);
    }

    [Fact]
    public void When_the_pool_overflows_the_element_that_left_longest_ago_goes()
    {
        var pool = new RetentionPool<string>(2);
        pool.Add("a", "A");
        pool.Add("b", "B");

        Assert.Equal("A", pool.Add("c", "C"));

        Assert.Equal(2, pool.Count);
        Assert.Equal(["B", "C"], pool.Elements);
        Assert.Equal(["b", "c"], pool.Ids.OrderBy(id => id));
    }

    [Fact]
    public void An_element_taken_back_and_held_again_is_the_most_recent()
    {
        var pool = new RetentionPool<string>(2);
        pool.Add("a", "A");
        pool.Add("b", "B");
        pool.Add("a", pool.Take("a")!);

        Assert.Equal("B", pool.Add("c", "C"));
    }

    [Fact]
    public void An_element_held_under_the_same_id_is_returned_to_be_removed()
    {
        var pool = new RetentionPool<string>(2);
        pool.Add("a", "old");
        pool.Add("b", "B");

        Assert.Equal("old", pool.Add("a", "new"));

        Assert.Equal(["B", "new"], pool.Elements);
    }

    [Fact]
    public void A_pool_without_capacity_holds_nothing()
    {
        var pool = new RetentionPool<string>(0);

        Assert.Equal("A", pool.Add("a", "A"));
        Assert.Equal(0, pool.Count);
    }

    [Theory]
    [InlineData(1, new[] { "A", "B" }, new[] { "C" })]
    [InlineData(0, new[] { "A", "B", "C" }, new string[0])]
    [InlineData(-1, new[] { "A", "B", "C" }, new string[0])]
    [InlineData(5, new string[0], new[] { "A", "B", "C" })]
    public void A_new_capacity_leaves_the_oldest_elements_to_be_removed(int capacity, string[] excess, string[] kept)
    {
        var pool = new RetentionPool<string>(3);
        pool.Add("a", "A");
        pool.Add("b", "B");
        pool.Add("c", "C");

        pool.Capacity = capacity;
        var removed = new List<string>();
        while (pool.TakeExcess() is { } gone) removed.Add(gone);

        Assert.Equal(excess, removed);
        Assert.Equal(kept, pool.Elements);
    }

    [Fact]
    public void The_pool_can_be_emptied_the_oldest_first()
    {
        var pool = new RetentionPool<string>(5);
        pool.Add("a", "A");
        pool.Add("b", "B");

        Assert.Equal("A", pool.TakeOldest());
        Assert.Equal("B", pool.TakeOldest());
        Assert.Null(pool.TakeOldest());
    }
}
