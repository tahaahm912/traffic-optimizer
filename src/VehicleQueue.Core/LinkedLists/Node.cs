namespace VehicleQueue.LinkedLists;

/// <summary>One node. Singly lists only use Next. Doubly lists use Next and Prev.</summary>
public sealed class Node<T>
{
    public T Value;
    public Node<T>? Next;
    public Node<T>? Prev;

    public Node(T value) { Value = value; }
}
