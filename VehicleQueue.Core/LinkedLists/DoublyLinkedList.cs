namespace VehicleQueue.LinkedLists;

/// <summary>Doubly linked list. head.Prev and tail.Next are null.</summary>
public sealed class DoublyLinkedList<T> : ListBase<T>
{
    public override string TypeName => "Doubly linked list";
    protected override string Arrow => " <-> ";
    protected override string Ending => " -> NULL";

    private Node<T> NodeFromNearestEnd(int position)
    {
        if (position <= count / 2) return NodeAt(position);
        Node<T> cur = tail!;
        for (int i = count - 1; i > position; i--) cur = cur.Prev!;
        return cur;
    }

    public override void InsertFirst(T value)
    {
        Node<T> n = new Node<T>(value);
        if (head == null) { head = n; tail = n; }
        else { n.Next = head; head.Prev = n; head = n; }
        count++;
    }

    public override void InsertLast(T value)
    {
        Node<T> n = new Node<T>(value);
        if (head == null) { head = n; tail = n; }
        else { n.Prev = tail; tail!.Next = n; tail = n; }
        count++;
    }

    public override void InsertAt(int position, T value)
    {
        CheckInsertPosition(position);
        if (position == 0) { InsertFirst(value); return; }
        if (position == count) { InsertLast(value); return; }
        Node<T> at = NodeFromNearestEnd(position);   // new node goes before this one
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
        head = head.Next;
        if (head == null) tail = null; else head.Prev = null;
        count--;
        return value;
    }

    public override T DeleteLast()
    {
        CheckNotEmpty();
        T value = tail!.Value;
        tail = tail.Prev;
        if (tail == null) head = null; else tail.Next = null;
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
        Node<T>? cur = head;
        while (cur != null)
        {
            Node<T>? next = cur.Next;
            cur.Next = cur.Prev;
            cur.Prev = next;
            cur = next;
        }
        Node<T>? oldHead = head;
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
        if (head == null || tail == null || head.Prev != null || tail.Next != null) return false;
        Node<T> cur = head;
        for (int i = 1; i < count; i++)
        {
            if (cur.Next == null || cur.Next.Prev != cur) return false;
            cur = cur.Next;
        }
        return cur == tail;
    }
}
