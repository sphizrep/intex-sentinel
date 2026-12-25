namespace IntExt.Core;

/// <summary>Ultimi N valori di una metrica, per i grafici del pannello Sistema.</summary>
public sealed class History(int capacity)
{
    private readonly double[] _values = new double[capacity];
    private int _start;

    public int Count { get; private set; }

    public void Add(double value)
    {
        if (Count < capacity)
        {
            _values[(_start + Count) % capacity] = value;
            Count++;
        }
        else
        {
            _values[_start] = value;
            _start = (_start + 1) % capacity;
        }
    }

    /// <summary>Valori dal più vecchio al più recente.</summary>
    public double[] ToArray()
    {
        var result = new double[Count];
        for (var i = 0; i < Count; i++) result[i] = _values[(_start + i) % capacity];
        return result;
    }

    public double Max => Count == 0 ? 0 : ToArray().Max();
}
