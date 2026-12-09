namespace ReviewLens.IntegrationTests.TestSupport;

internal static class EnumTheoryData
{
    public static TheoryData<T> All<T>() where T : struct, Enum
    {
        var data = new TheoryData<T>();
        foreach (var value in Enum.GetValues<T>())
        {
            data.Add(value);
        }

        return data;
    }
}
