using VehicleQueue.Models;

namespace VehicleQueue.Searching;

/// <summary>What to look for. Every field left empty (null, 0 or blank) matches everything.</summary>
public sealed class VehicleQuery
{
    /// <summary>Part of the vehicle ID, e.g. "AMB" or "0012". Matched ignoring case.</summary>
    public string? IdContains;
    public string? Type;
    public int RoadId;
    public string? Lane;
    public VehicleStatus? Status;
    public int MinWait;
}

/// <summary>Result of a search: the matches plus how much work the search did, for comparing algorithms.</summary>
public sealed class SearchResult
{
    public VehicleRecord[] Matches = Array.Empty<VehicleRecord>();
    /// <summary>Records looked at.</summary>
    public int Examined;
    /// <summary>Key or field comparisons made.</summary>
    public int Comparisons;
}

/// <summary>
/// Searching algorithms for vehicles.
///   LinearById   : sequential search, O(n). Used to show how much work the hash table saves.
///   Filter       : sequential search with several conditions (type, road, lane, status, wait, part of the ID). O(n).
///   ContainsText : brute-force (naive) pattern matching, O(n·m), for "ID contains ...".
/// Exact ID lookups go through the hash table instead (O(1) on average), see TrafficEngine.LookupVehicle.
/// </summary>
public static class VehicleSearch
{
    /// <summary>Sequential search for one ID. 'comparisons' says how many IDs were compared.</summary>
    public static VehicleRecord? LinearById(VehicleRecord[] items, string id, out int comparisons)
    {
        comparisons = 0;
        string key = (id ?? "").Trim();
        for (int i = 0; i < items.Length; i++)
        {
            comparisons++;
            if (string.Equals(items[i].VehicleId, key, StringComparison.OrdinalIgnoreCase)) return items[i];
        }
        return null;
    }

    /// <summary>Sequential search that keeps every record matching all the conditions, in the order given.</summary>
    public static SearchResult Filter(VehicleRecord[] items, VehicleQuery q)
    {
        SearchResult r = new SearchResult();
        VehicleRecord[] buffer = new VehicleRecord[items.Length];
        int found = 0;
        for (int i = 0; i < items.Length; i++)
        {
            r.Examined++;
            if (Matches(items[i], q, ref r.Comparisons)) buffer[found++] = items[i];
        }
        r.Matches = new VehicleRecord[found];
        for (int i = 0; i < found; i++) r.Matches[i] = buffer[i];
        return r;
    }

    /// <summary>True when one vehicle meets every condition of the query. Stops at the first condition that fails.</summary>
    public static bool Matches(VehicleRecord v, VehicleQuery q, ref int comparisons)
    {
        if (q.RoadId != 0) { comparisons++; if (v.RoadId != q.RoadId) return false; }
        if (!string.IsNullOrEmpty(q.Lane)) { comparisons++; if (v.Lane != q.Lane) return false; }
        if (!string.IsNullOrEmpty(q.Type)) { comparisons++; if (!string.Equals(v.VehicleType, q.Type, StringComparison.OrdinalIgnoreCase)) return false; }
        if (q.Status != null) { comparisons++; if (v.Status != q.Status) return false; }
        if (q.MinWait > 0) { comparisons++; if (v.WaitSeconds < q.MinWait) return false; }
        string part = (q.IdContains ?? "").Trim();
        if (part.Length > 0 && !ContainsText(v.VehicleId, part, ref comparisons)) return false;
        return true;
    }

    /// <summary>
    /// Naive pattern matching: try the pattern at every start position of the text and compare character by character.
    /// Ignores case. Adds the number of character comparisons to 'comparisons'.
    /// </summary>
    public static bool ContainsText(string text, string pattern, ref int comparisons)
    {
        int n = text.Length, m = pattern.Length;
        if (m == 0) return true;
        for (int start = 0; start + m <= n; start++)
        {
            int k = 0;
            while (k < m)
            {
                comparisons++;
                if (char.ToUpperInvariant(text[start + k]) != char.ToUpperInvariant(pattern[k])) break;
                k++;
            }
            if (k == m) return true;
        }
        return false;
    }
}
