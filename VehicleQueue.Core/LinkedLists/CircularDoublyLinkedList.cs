namespace VehicleQueue.LinkedLists;

/// <summary>Circular doubly linked list. tail.Next is head and head.Prev is tail. Every loop is bounded by Count.</summary>
public sealed class CircularDoublyLinkedList<T> : ListBase<T>
{
    public override string TypeName => "Circular doubly linked list";
    protected override string Arrow => " <-> ";
    protected override string Ending => " <-> (back to HEAD)";

    private void MakeSingleCircular(T value)
    {
        MakeSingle(value);
        head!.Next = head;
        head.Prev = head;
    }

    private Node<T> NodeFromNearestEnd(int position)
    {
        if (position <= count / 2) return NodeAt(position);
        Node<T> cur = tail!;
        for (int i = count - 1; i > position; i--) cur = cur.Prev!;
        return cur;
    }

    public override void InsertFirst(T value)
    {
        if (head == null) { MakeSingleCircular(value); return; }
        Node<T> n = new Node<T>(value);
        n.Next = head;
        n.Prev = tail;
        head.Prev = n;
        tail!.Next = n;
        head = n;
        count++;
    }

    public override void InsertLast(T value)
    {
        if (head == null) { MakeSingleCircular(value); return; }
        Node<T> n = new Node<T>(value);
        n.Next = head;
        n.Prev = tail;
        tail!.Next = n;
        head.Prev = n;
        tail = n;
        count++;
    }

    public override void InsertAt(int position, T value)
    {
        CheckInsertPosition(position);
        if (position == 0) { InsertFirst(value); return; }
        if (position == count) { InsertLast(value); return; }
        Node<T> at = NodeFromNearestEnd(position);
        Node<T> before = at.Prev!;
        Node<T> n = new Node<T>(value);
        n.Prev = before;
        n.Next = at;
        before.Next = n;
        at.Prev = n;
        count++;
    }

    public override T DeleteFirst()
    {
        CheckNotEmpty();
        T value = head!.Value;
        if (count == 1) { Clear(); return value; }
        head = head.Next;
        head!.Prev = tail;
        tail!.Next = head;
        count--;
        return value;
    }

    public override T DeleteLast()
    {
        CheckNotEmpty();
        T value = tail!.Value;
        if (count == 1) { Clear(); return value; }
        tail = tail.Prev;
        tail!.Next = head;
        head!.Prev = tail;
        count--;
        return value;
    }

    public override T DeleteAt(int position)
    {
        CheckPosition(position);
        if (position == 0) return DeleteFirst();
        if (position == count - 1) return DeleteLast();
        Node<T> doomed = NodeFromNearestEnd(position);
        doomed.Prev!.Next = doomed.Next;
        doomed.Next!.Prev = doomed.Prev;
        count--;
        return doomed.Value;
    }

    public override void Reverse()
    {
        if (count < 2) return;
        Node<T> cur = head!;
        for (int i = 0; i < count; i++)
        {
            Node<T> next = cur.Next!;
            cur.Next = cur.Prev;
            cur.Prev = next;
            cur = next;
        }
        Node<T> oldHead = head!;
        head = tail;
        tail = oldHead;
    }

    /// <summary>Walk backwards from the tail, Count nodes. Proves the Prev links are right.</summary>
    public T[] ToArrayBackward()
    {
        T[] result = new T[count];
        Node<T>? cur = tail;
        for (int i = 0; i < count; i++)
        {
            result[i] = cur!.Value;
            cur = cur.Prev;
        }
        return result;
    }

    public override bool CheckLinks()
    {
        if (count == 0) return head == null && tail == null;
        if (head == null || tail == null || tail.Next != head || head.Prev != tail) return false;
        Node<T> cur = head;
        for (int i = 1; i < count; i++)
        {
            if (cur.Next == null || cur.Next == head || cur.Next.Prev != cur) return false;
            cur = cur.Next;
        }
        return cur == tail;
    }
}
