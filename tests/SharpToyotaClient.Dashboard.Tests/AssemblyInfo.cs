using Xunit;

// The credential tests mutate process-wide environment variables (TOYOTA_*), so the suite runs
// sequentially; the whole run still takes a few seconds.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
