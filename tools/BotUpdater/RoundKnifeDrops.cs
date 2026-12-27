namespace BotStudio;

internal sealed class RoundKnifeDrops
{
    private readonly HashSet<(uint Donor, uint Recipient)> delivered = new();
    public int Count => delivered.Count;
    public void Clear() => delivered.Clear();
    public bool Has(uint donor, uint recipient) => delivered.Contains((donor, recipient));

    public bool Place(uint donor, uint recipient, Func<bool> spawn)
    {
        if (donor == recipient || Has(donor, recipient) || !spawn()) return false;
        delivered.Add((donor, recipient));
        return true;
    }
}
