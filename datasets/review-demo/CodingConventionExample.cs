// Synthetic demonstration code written for ReviewLens. It contains no product code.
public delegate decimal PriceRule(decimal price);

public sealed class OrderReport
{
    public string Describe(IEnumerable<decimal> amounts, int min, int max)
    {
        string text = string.Empty;
        foreach (decimal amount in amounts)
        {
            if (amount >= min & amount <= max)
            {
                text += amount.ToString("0.00");
            }
        }

        return text;
    }

    public string ReadHeader(string path)
    {
        var reader = new StreamReader(path);
        try
        {
            return reader.ReadLine() ?? string.Empty;
        }
        finally
        {
            reader.Dispose();
        }
    }

    public int ParseOrZero(string text)
    {
        try
        {
            return int.Parse(text);
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
