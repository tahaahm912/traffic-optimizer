namespace VehicleQueue.LinkedLists;

/// <summary>
/// Operations every required list type supports. Positions are 0-based.
/// Invalid positions throw ArgumentOutOfRangeException. Deleting from an empty list throws InvalidOperationException.
/// </summary>
public interface IRecordList<T>
{
    string TypeName { get; }
    int Count { get; }
    bool IsEmpty { get; }

    void InsertFirst(T value);
    void InsertLast(T value);
    void InsertAt(int position, T value);

    T DeleteFirst();
    T DeleteLast();
    T DeleteAt(int position);

    T GetAt(int position);
    void UpdateAt(int position, T value);
    int FindIndex(Predicate<T> match);   // -1 if not found
    void Reverse();

    /// <summary>Index of the middle node (lower middle when the count is even), found with a slow and a fast pointer.</summary>
    int MiddleIndex();

    /// <summary>Keeps the first node for each key and deletes later nodes with the same key. Returns how many were removed.</summary>
    int RemoveDuplicates(Func<T, object> keyOf);

    /// <summary>Insert so that an already ordered list stays ordered. 'before(a, b)' is true when a must come before b. Equal items go after existing ones.</summary>
    void InsertSorted(T value, Func<T, T, bool> before);
    void Clear();

    /// <summary>Walks exactly Count nodes from the head, so circular lists cannot loop forever.</summary>
    T[] ToArray();

    /// <summary>Text drawing of the nodes and their links.</summary>
    string Describe();

    /// <summary>True if the head/tail/Next/Prev links obey the rules of this list type.</summary>
    bool CheckLinks();
}
