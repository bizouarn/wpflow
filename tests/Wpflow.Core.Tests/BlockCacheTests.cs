using Wpflow.Core;

namespace Wpflow.Core.Tests;

public class BlockCacheTests
{
    private readonly record struct Item(int Id, string Color);

    private static List<Item> Items(int count) => Enumerable.Range(0, count).Select(i => new Item(i, "grey")).ToList();

    private static int[] Versions(BlockCache<Item> cache) => cache.Blocks.Select(b => b.Version).ToArray();

    private static Item[] All(BlockCache<Item> cache) => cache.Blocks.SelectMany(b => b.Items).ToArray();

    [Fact]
    public void The_items_are_split_into_blocks_in_order()
    {
        var cache = new BlockCache<Item>();

        cache.Update(Items(120));

        Assert.Equal([50, 50, 20], cache.Blocks.Select(b => b.Count));
        Assert.Equal(Items(120), All(cache));
    }

    [Fact]
    public void Nothing_changes_for_the_same_items()
    {
        var cache = new BlockCache<Item>();
        cache.Update(Items(120));
        var before = Versions(cache);

        cache.Update(Items(120));

        Assert.Equal(before, Versions(cache));
    }

    [Fact]
    public void A_changed_item_changes_only_its_block()
    {
        var cache = new BlockCache<Item>();
        cache.Update(Items(120));
        var before = Versions(cache);
        var items = Items(120);
        items[75] = items[75] with { Color = "red" };

        cache.Update(items);

        var after = Versions(cache);
        Assert.Equal(before[0], after[0]);
        Assert.NotEqual(before[1], after[1]);
        Assert.Equal(before[2], after[2]);
        Assert.Equal(items, All(cache));
    }

    [Fact]
    public void A_removal_changes_its_block_and_those_after_it()
    {
        var cache = new BlockCache<Item>();
        cache.Update(Items(120));
        var before = Versions(cache);
        var items = Items(120);
        items.RemoveAt(10);

        cache.Update(items);

        var after = Versions(cache);
        Assert.All(Enumerable.Range(0, 3), i => Assert.NotEqual(before[i], after[i]));
        Assert.Equal(items, All(cache));
    }

    [Fact]
    public void An_addition_changes_only_the_last_block_or_adds_one()
    {
        var cache = new BlockCache<Item>();
        cache.Update(Items(120));
        var before = Versions(cache);

        cache.Update(Items(121));

        var after = Versions(cache);
        Assert.Equal(before.Take(2), after.Take(2));
        Assert.NotEqual(before[2], after[2]);

        cache.Update(Items(150)); // fills the block
        cache.Update(Items(151)); // opens a new one
        Assert.Equal(4, cache.Blocks.Count);
        Assert.Equal(Items(151), All(cache));
    }

    [Fact]
    public void Blocks_that_are_no_longer_needed_go_away()
    {
        var cache = new BlockCache<Item>();
        cache.Update(Items(120));
        var first = cache.Blocks[0].Version;

        cache.Update(Items(30));

        Assert.Single(cache.Blocks);
        Assert.NotEqual(first, cache.Blocks[0].Version); // it is shorter: it must be drawn again
        Assert.Equal(Items(30), All(cache));
        cache.Update([]);
        Assert.Empty(cache.Blocks);
    }

    [Fact]
    public void Forcing_changes_every_block()
    {
        var cache = new BlockCache<Item>();
        cache.Update(Items(120));
        var before = Versions(cache);

        cache.Update(Items(120), force: true);

        Assert.All(Enumerable.Range(0, 3), i => Assert.NotEqual(before[i], Versions(cache)[i]));
    }

    [Fact]
    public void Versions_never_repeat_across_blocks()
    {
        var cache = new BlockCache<Item>();
        cache.Update(Items(120));
        cache.Update(Items(120), force: true);

        Assert.Equal(3, Versions(cache).Distinct().Count());
    }
}
