// Synthetic demonstration code written for ReviewLens. It contains no product code.
public interface dataStore
{
    void saveOrder(int OrderId);
}

public sealed class orderProcessor : dataStore
{
    public void saveOrder(int OrderId)
    {
    }
}
