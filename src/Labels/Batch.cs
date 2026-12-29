namespace StickerBench.Labels;

public static class Batch
{
    /// <summary>
    /// Prints rows one at a time. If it stops or fails partway, the rows that printed are unticked, so printing again
    /// carries on with the rest. Returns how many rows printed.
    /// </summary>
    public static async Task<int> RunAsync(IReadOnlyList<DataRow> rows, Func<DataRow, int, Task> print, Func<bool> stop)
    {
        var done = 0;
        try
        {
            foreach (var row in rows)
            {
                if (stop()) break;
                await print(row, done);
                done++;
            }
        }
        finally
        {
            if (done < rows.Count) foreach (var row in rows.Take(done)) row.Ticked = false;
        }
        return done;
    }
}
