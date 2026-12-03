namespace Wpflow.Core.Tests;

public class NearestBatchTests
{
    private static Rect At(double x, double y) => new(x - 5, y - 5, 10, 10);

    private static NearestBatch Line(params double[] positions)
    {
        var batch = new NearestBatch();
        batch.Clear(new XYPosition(0, 0));
        for (var i = 0; i < positions.Length; i++) batch.Add(i, At(positions[i], 0));
        return batch;
    }

    private static int[] Taken(NearestBatch batch, int count) => Enumerable.Range(0, count).Where(i => !batch.Leaves(i)).ToArray();

    [Fact]
    public void The_closest_to_the_center_are_taken_whatever_their_order()
    {
        var batch = Line(500, -20, 300, 10, -400);

        batch.Take(2);

        Assert.Equal([1, 3], Taken(batch, 5));
        Assert.True(batch.LeavesSome);
    }

    [Fact]
    public void A_batch_large_enough_takes_everything()
    {
        var batch = Line(500, -20);

        batch.Take(2);

        Assert.Equal([0, 1], Taken(batch, 2));
        Assert.False(batch.LeavesSome);
    }

    [Fact]
    public void Candidates_are_drawn_from_the_closest_to_the_farthest_then_by_number()
    {
        var batch = Line(30, -10, 20, 10, -30);
        var drawn = new List<int>();

        while (batch.TryTakeNext(out var index)) drawn.Add(index);

        Assert.Equal([1, 3, 2, 0, 4], drawn);
        Assert.False(batch.LeavesSome);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(50)]
    [InlineData(999)]
    public void The_batch_is_the_one_a_full_sort_would_give(int size)
    {
        var random = new Random(1);
        var positions = Enumerable.Range(0, 1000).Select(_ => (double)random.Next(-300, 300)).ToArray(); // with ties
        var expected = Enumerable.Range(0, 1000).OrderBy(i => Math.Abs(positions[i])).ThenBy(i => i).Take(size).OrderBy(i => i).ToArray();
        var batch = Line(positions);

        batch.Take(size);

        Assert.Equal(expected, Taken(batch, 1000));
    }

    [Fact]
    public void Clearing_ranks_around_the_new_center()
    {
        var batch = Line(0, 100, 200);
        batch.Take(1);

        batch.Clear(new XYPosition(200, 0));
        Assert.False(batch.Leaves(1)); // forgotten
        batch.Add(0, At(0, 0));
        batch.Add(1, At(200, 0));
        batch.Take(1);

        Assert.Equal([1], Taken(batch, 2));
    }
}
