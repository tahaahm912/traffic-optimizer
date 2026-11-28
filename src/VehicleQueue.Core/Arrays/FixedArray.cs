namespace VehicleQueue.Arrays;

/// <summary>
/// A fixed-capacity array with an "active size". Items live in a plain T[].
/// Insert and delete shift elements by hand with loops. No List&lt;T&gt; is used.
/// The road table in the application and the Array Laboratory both use this class.
/// </summary>
public sealed class FixedArray<T>
{
    private T[] items;
    private int count;

    /// <summary>How many elements the last insert or delete had to shift.</summary>
    public int LastShiftCount { get; private set; }

    public FixedArray(int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be at least 1.");
        items = new T[capacity];
    }

    public int Count => count;
    public int Capacity => items.Length;
    public bool IsEmpty => count == 0;
    public bool IsFull => count == items.Length;

    public T this[int index]
    {
        get { CheckIndex(index); return items[index]; }
        set { CheckIndex(index); items[index] = value; }
    }

    private void CheckIndex(int index)
    {
        if (index < 0 || index >= count)
            throw new IndexOutOfRangeException($"Index {index} is outside the active range 0..{count - 1}.");
    }

    /// <summary>Append at the end. O(1).</summary>
    public void Add(T value)
    {
        if (IsFull) throw new InvalidOperationException($"Array is full (capacity {Capacity}).");
        items[count] = value;
        count++;
        LastShiftCount = 0;
    }

    /// <summary>Insert at an index, shifting later elements right. O(n).</summary>
    public void InsertAt(int index, T value)
    {
        if (index < 0 || index > count)
            throw new IndexOutOfRangeException($"Insert position {index} must be between 0 and {count}.");
        if (IsFull) throw new InvalidOperationException($"Array is full (capacity {Capacity}).");
        int shifts = 0;
        for (int i = count; i > index; i--)
        {
            items[i] = items[i - 1];
            shifts++;
        }
        items[index] = value;
        count++;
        LastShiftCount = shifts;
    }

    /// <summary>Remove at an index, shifting later elements left. O(n).</summary>
    public T RemoveAt(int index)
    {
        CheckIndex(index);
        T removed = items[index];
        int shifts = 0;
        for (int i = index; i < count - 1; i++)
        {
            items[i] = items[i + 1];
            shifts++;
        }
        count--;
        items[count] = default!;
        LastShiftCount = shifts;
        return removed;
    }

    /// <summary>Linear search. Returns the index or -1. O(n).</summary>
    public int IndexOf(Predicate<T> match)
    {
        for (int i = 0; i < count; i++)
            if (match(items[i])) return i;
        return -1;
    }

    /// <summary>Make a bigger (or smaller, but not below Count) backing array and copy the items over. O(n).</summary>
    public void Resize(int newCapacity)
    {
        if (newCapacity < count)
            throw new ArgumentOutOfRangeException(nameof(newCapacity), $"New capacity {newCapacity} is below the active size {count}.");
        if (newCapacity <= 0) throw new ArgumentOutOfRangeException(nameof(newCapacity));
        T[] bigger = new T[newCapacity];
        for (int i = 0; i < count; i++) bigger[i] = items[i];
        items = bigger;
    }

    /// <summary>Reverse the active elements in place. O(n).</summary>
    public void Reverse()
    {
        int i = 0, j = count - 1;
        while (i < j)
        {
            T tmp = items[i];
            items[i] = items[j];
            items[j] = tmp;
            i++; j--;
        }
    }

    /// <summary>Remove everything (the capacity stays the same).</summary>
    public void Clear()
    {
        for (int i = 0; i < count; i++) items[i] = default!;
        count = 0;
    }

    /// <summary>Copy of the active elements as a new T[] of length Count.</summary>
    public T[] ToArray()
    {
        T[] copy = new T[count];
        for (int i = 0; i < count; i++) copy[i] = items[i];
        return copy;
    }

    /// <summary>Shallow copy with the same capacity.</summary>
    public FixedArray<T> Copy()
    {
        FixedArray<T> c = new FixedArray<T>(Capacity);
        for (int i = 0; i < count; i++) c.Add(items[i]);
        return c;
    }

    /// <summary>Build a new array holding all of a, then all of b.</summary>
    public static FixedArray<T> Merge(FixedArray<T> a, FixedArray<T> b)
    {
        int total = a.Count + b.Count;
        FixedArray<T> merged = new FixedArray<T>(total == 0 ? 1 : total);
        for (int i = 0; i < a.Count; i++) merged.Add(a.items[i]);
        for (int i = 0; i < b.Count; i++) merged.Add(b.items[i]);
        return merged;
    }

    /// <summary>Wrap existing values in a FixedArray with the given capacity.</summary>
    public static FixedArray<T> FromValues(T[] values, int capacity)
    {
        if (capacity < values.Length) capacity = values.Length;
        if (capacity == 0) capacity = 1;
        FixedArray<T> arr = new FixedArray<T>(capacity);
        for (int i = 0; i < values.Length; i++) arr.Add(values[i]);
        return arr;
    }
}
