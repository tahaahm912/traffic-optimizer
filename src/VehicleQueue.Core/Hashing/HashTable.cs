namespace VehicleQueue.Hashing;

/// <summary>What one hash-table lookup did: where it looked and how many keys it compared.</summary>
public sealed class HashLookup<TValue> where TValue : class
{
    public string Key = "";
    public TValue? Value;
    public bool Found => Value != null;
    /// <summary>The bucket (array slot) the key hashes to.</summary>
    public int Bucket;
    /// <summary>How many keys in that bucket's chain were compared before the answer was known.</summary>
    public int Probes;
    /// <summary>How long that bucket's chain is.</summary>
    public int ChainLength;
}

/// <summary>
/// Hash table with separate chaining, written by hand (no Dictionary).
///   - An array of buckets. Each bucket is the head of a singly linked chain of entries.
///   - hash(key) = polynomial rolling hash (h = h * 31 + character) on the upper-case key, then h mod bucketCount.
///   - Two keys with the same bucket (a collision) simply sit in the same chain.
///   - When the load factor (entries / buckets) would go above 0.75, the table grows to the next prime above twice
///     its size and every entry is re-hashed. That keeps chains short, so Add, Get and Remove stay O(1) on average.
/// Keys are compared ignoring case, so "v-0001" and "V-0001" are the same vehicle ID.
/// </summary>
public sealed class HashTable<TValue> where TValue : class
{
    private sealed class Entry
    {
        public string Key;
        public TValue Value;
        public Entry? Next;
        public Entry(string key, TValue value, Entry? next) { Key = key; Value = value; Next = next; }
    }

    public const double MaxLoadFactor = 0.75;
    private Entry?[] buckets;
    private int count;
    public int Resizes { get; private set; }

    public HashTable(int initialBuckets = 53)
    {
        buckets = new Entry?[NextPrime(Math.Max(3, initialBuckets))];
    }

    public int Count => count;
    public int BucketCount => buckets.Length;
    public double LoadFactor => (double)count / buckets.Length;

    /// <summary>Upper-case and trimmed: the form every key is stored and compared in.</summary>
    public static string Normalize(string key) => (key ?? "").Trim().ToUpperInvariant();

    /// <summary>Polynomial rolling hash. 'unchecked' lets the number wrap around instead of overflowing.</summary>
    public static uint HashCode(string normalizedKey)
    {
        uint h = 0;
        unchecked
        {
            for (int i = 0; i < normalizedKey.Length; i++) h = h * 31 + normalizedKey[i];
        }
        return h;
    }

    public int BucketOf(string key) => (int)(HashCode(Normalize(key)) % (uint)buckets.Length);

    /// <summary>Adds the key. Returns false (and changes nothing) if the key is already in the table. O(1) average.</summary>
    public bool Add(string key, TValue value)
    {
        string k = Normalize(key);
        if (k.Length == 0) throw new ArgumentException("A key cannot be blank.");
        if (Find(k).Found) return false;
        if (count + 1 > buckets.Length * MaxLoadFactor) Grow();
        int b = (int)(HashCode(k) % (uint)buckets.Length);
        buckets[b] = new Entry(k, value, buckets[b]);   // new entry goes at the head of the chain: O(1)
        count++;
        return true;
    }

    /// <summary>Looks a key up and reports the bucket and the number of comparisons. O(1) average.</summary>
    public HashLookup<TValue> Find(string key)
    {
        string k = Normalize(key);
        HashLookup<TValue> r = new HashLookup<TValue> { Key = k, Bucket = (int)(HashCode(k) % (uint)buckets.Length) };
        for (Entry? e = buckets[r.Bucket]; e != null; e = e.Next) r.ChainLength++;
        for (Entry? e = buckets[r.Bucket]; e != null; e = e.Next)
        {
            r.Probes++;
            if (e.Key == k) { r.Value = e.Value; break; }
        }
        return r;
    }

    public TValue? Get(string key) => Find(key).Value;

    public bool ContainsKey(string key) => Find(key).Found;

    /// <summary>Replaces the value stored for an existing key. Returns false if the key is not there.</summary>
    public bool Update(string key, TValue value)
    {
        string k = Normalize(key);
        int b = (int)(HashCode(k) % (uint)buckets.Length);
        for (Entry? e = buckets[b]; e != null; e = e.Next)
            if (e.Key == k) { e.Value = value; return true; }
        return false;
    }

    /// <summary>Unlinks the key from its chain. Returns false if it was not there. O(1) average.</summary>
    public bool Remove(string key)
    {
        string k = Normalize(key);
        int b = (int)(HashCode(k) % (uint)buckets.Length);
        Entry? prev = null;
        for (Entry? e = buckets[b]; e != null; prev = e, e = e.Next)
        {
            if (e.Key != k) continue;
            if (prev == null) buckets[b] = e.Next; else prev.Next = e.Next;
            count--;
            return true;
        }
        return false;
    }

    public void Clear()
    {
        buckets = new Entry?[buckets.Length];
        count = 0;
    }

    /// <summary>Every value, bucket by bucket (not in any useful order).</summary>
    public TValue[] Values()
    {
        TValue[] result = new TValue[count];
        int at = 0;
        for (int b = 0; b < buckets.Length; b++)
            for (Entry? e = buckets[b]; e != null; e = e.Next) result[at++] = e.Value;
        return result;
    }

    /// <summary>How many buckets hold at least one key.</summary>
    public int UsedBuckets()
    {
        int used = 0;
        for (int b = 0; b < buckets.Length; b++) if (buckets[b] != null) used++;
        return used;
    }

    /// <summary>The longest chain. With a good hash and load factor at most 0.75 this stays small.</summary>
    public int LongestChain()
    {
        int longest = 0;
        for (int b = 0; b < buckets.Length; b++)
        {
            int n = 0;
            for (Entry? e = buckets[b]; e != null; e = e.Next) n++;
            if (n > longest) longest = n;
        }
        return longest;
    }

    /// <summary>The keys in buckets [from, from + howMany), chain order. For drawing the table on the web page.</summary>
    public string[][] Snapshot(int from, int howMany)
    {
        if (from < 0) from = 0;
        int end = Math.Min(buckets.Length, from + Math.Max(0, howMany));
        string[][] rows = new string[Math.Max(0, end - from)][];
        for (int b = from; b < end; b++)
        {
            int n = 0;
            for (Entry? e = buckets[b]; e != null; e = e.Next) n++;
            string[] keys = new string[n];
            int i = 0;
            for (Entry? e = buckets[b]; e != null; e = e.Next) keys[i++] = e.Key;
            rows[b - from] = keys;
        }
        return rows;
    }

    /// <summary>Re-hash every entry into a bigger bucket array (next prime above twice the size).</summary>
    private void Grow()
    {
        Entry?[] old = buckets;
        buckets = new Entry?[NextPrime(old.Length * 2 + 1)];
        for (int b = 0; b < old.Length; b++)
        {
            Entry? e = old[b];
            while (e != null)
            {
                Entry? next = e.Next;
                int nb = (int)(HashCode(e.Key) % (uint)buckets.Length);
                e.Next = buckets[nb];
                buckets[nb] = e;
                e = next;
            }
        }
        Resizes++;
    }

    /// <summary>A prime bucket count spreads the hash values more evenly over the buckets.</summary>
    public static int NextPrime(int n)
    {
        if (n <= 2) return 2;
        if (n % 2 == 0) n++;
        while (!IsPrime(n)) n += 2;
        return n;
    }

    private static bool IsPrime(int n)
    {
        if (n < 2) return false;
        if (n % 2 == 0) return n == 2;
        for (int d = 3; (long)d * d <= n; d += 2) if (n % d == 0) return false;
        return true;
    }
}
