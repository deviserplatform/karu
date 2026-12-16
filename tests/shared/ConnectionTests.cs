namespace Karu.Tests;

public class ConnectionTests
{
    [DbFact]
    public void Each_call_returns_a_new_connection()
    {
        using var db = new TestDb();
        using var a = db.Open();
        using var b = db.Open();
        Assert.NotSame(a, b);
    }
}
