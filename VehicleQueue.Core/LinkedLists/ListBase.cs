using System.Text;

namespace VehicleQueue.LinkedLists;

/// <summary>Fields and read-only operations shared by the four list types. Inserts, deletes and reverse live in the subclasses.</summary>
public abstract class ListBase<T> : IRecordList<T>
{
    protected Node<T>? head;
    protected Node<T>? tail;
    protected int count;

    public abstract string TypeName { get; }
    public int Count => count;
    public bool IsEmpty => count == 0;

    public Node<T>? Head => head;
    public Node<T>? Tail => tail;

    public abstract void InsertFirst(T value);
    public abstract void InsertLast(T value);
    public abstract void InsertAt(int position, T value);
    public abstract T DeleteFirst();
    public abstract T DeleteLast();
    public abstract T DeleteAt(int position);
    public abstract void Reverse();
    public abstract bool CheckLinks();
    protected abstract string Arrow { get; }
    protected abstract string Ending { get; }

    protected void CheckInsertPosition(int position)
    {
        if (position < 0 || position > count)
            throw new ArgumentOutOfRangeException(nameof(position), $"Insert position {position} must be between 0 and {count}.");
    }

    protected void CheckPosition(int position)
    {
        if (position < 0 || position >= count)
            throw new ArgumentOutOfRangeException(nameof(position), $"Position {position} must be between 0 and {count - 1}.");
    }

    protected void CheckNotEmpty()
    {
        if (count == 0) throw new InvalidOperationException("The list is empty.");
    }

    /// <summary>Walk forward from the head 'position' times. Bounded by position, so safe on circular lists.</summary>
    protected Node<T> NodeAt(int position)
    {
        Node<T> cur = head!;
        for (int i = 0; i < position; i++) cur = cur.Next!;
        return cur;
    }

    public T GetAt(int position)
    {
        CheckPosition(position);
        return NodeAt(position).Value;
    }

    public void UpdateAt(int position, T value)
    {
        CheckPosition(position);
        NodeAt(position).Value = value;
    }

    public int FindIndex(Predicate<T> match)
    {
        Node<T>? cur = head;
        for (int i = 0; i < count; i++)
        {
            if (match(cur!.Value)) return i;
            cur = cur.Next;
        }
        return -1;
    }

    public int MiddleIndex()
    {
        CheckNotEmpty();
        Node<T> slow = head!, fast = head!;
        int slowIndex = 0, fastIndex = 0;
        while (fastIndex + 2 <= count - 1)   // the fast pointer moves two nodes for each one of the slow pointer
        {
            slow = slow.Next!;
            fast = fast.Next!.Next!;
            slowIndex++;
            fastIndex += 2;
        }
        return slowIndex;
    }

    public int RemoveDuplicates(Func<T, object> keyOf)
    {
        int removed = 0;
        Node<T>? cur = head;
        for (int i = 0; i < count; i++)
        {
            object key = keyOf(cur!.Value);
            Node<T>? run = cur.Next;
            int j = i + 1;
            while (j < count)
            {
                Node<T>? next = run!.Next;
                if (Equals(key, keyOf(run.Value))) { DeleteAt(j); removed++; }
                else j++;
                run = next;
            }
            cur = cur.Next;
        }
        return removed;
    }

    public void InsertSorted(T value, Func<T, T, bool> before)
    {
        int position = 0;
        Node<T>? cur = head;
        while (position < count && !before(value, cur!.Value))
        {
            cur = cur.Next;
            position++;
        }
        InsertAt(position, value);
    }

    public void Clear()
    {
        head = null;
        tail = null;
        count = 0;
    }

    public T[] ToArray()
    {
        T[] result = new T[count];
        Node<T>? cur = head;
        for (int i = 0; i < count; i++)
        {
            result[i] = cur!.Value;
            cur = cur.Next;
        }
        return result;
    }

    public string Describe()
    {
        if (count == 0) return "HEAD -> (empty)";
        StringBuilder sb = new StringBuilder("HEAD -> ");
        Node<T>? cur = head;
        for (int i = 0; i < count; i++)
        {
            sb.Append('[').Append(cur!.Value).Append(']');
            if (i < count - 1) sb.Append(Arrow);
            cur = cur.Next;
        }
        sb.Append(Ending);
        return sb.ToString();
    }

    protected void MakeSingle(T value)
    {
        Node<T> n = new Node<T>(value);
        head = n;
        tail = n;
        count = 1;
    }
}
