using System.Collections.Generic;
using System.Linq;

namespace JsonXmlDiff
{
    public enum DiffKind { Same, Added, Removed, Changed }

    public sealed class DiffRow
    {
        public DiffRow(string path, string left, string right)
        {
            Path = path; Left = left; Right = right;
        }

        public string Path { get; }
        public string Left { get; }    // null = absent on the left
        public string Right { get; }   // null = absent on the right

        public DiffKind Kind =>
            Left == null ? DiffKind.Added :
            Right == null ? DiffKind.Removed :
            Left == Right ? DiffKind.Same : DiffKind.Changed;
    }

    public sealed class DiffResult
    {
        public DiffResult(IEnumerable<DiffRow> rows, bool keysOnly)
        {
            Rows = rows.ToList();
            KeysOnly = keysOnly;
        }

        public IReadOnlyList<DiffRow> Rows { get; }
        public bool KeysOnly { get; }

        public int Count(DiffKind kind) { return Rows.Count(r => r.Kind == kind); }

        /// <summary>One line per direction; going right-to-left, added and removed swap.</summary>
        public string Summary(string left, string right)
        {
            int added = Count(DiffKind.Added), removed = Count(DiffKind.Removed);
            int changed = Count(DiffKind.Changed), same = Count(DiffKind.Same);

            string Line(string from, string to, int keysAdded, int keysRemoved) =>
                $"{from} -> {to}:  +{keysAdded} keys added  -{keysRemoved} keys removed" +
                (KeysOnly ? "" : $"  ~{changed} values updated") + $"  ({same} same)";

            return Line(left, right, added, removed) + "\n" + Line(right, left, removed, added);
        }
    }
}
