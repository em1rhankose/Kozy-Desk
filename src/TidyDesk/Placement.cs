using System;
using System.Collections.Generic;

namespace TidyDesk;

/// <summary>Masaüstü simge ızgarası: ilk karenin konumu, kare aralığı ve ekrana sığan kare sayısı.</summary>
public readonly struct IconGrid
{
    public IconGrid(int originX, int originY, int spacingX, int spacingY, int columns, int rows, bool snap)
    {
        OriginX = originX; OriginY = originY;
        SpacingX = Math.Max(1, spacingX); SpacingY = Math.Max(1, spacingY);
        Columns = Math.Max(1, columns); Rows = Math.Max(1, rows);
        Snap = snap;
    }

    public int OriginX { get; }
    public int OriginY { get; }
    public int SpacingX { get; }
    public int SpacingY { get; }
    public int Columns { get; }
    public int Rows { get; }
    /// <summary>"Simgeleri kılavuza hizala" açık mı?</summary>
    public bool Snap { get; }

    public (int Col, int Row) CellOf(IconPosition p) =>
        (Clamp((int)Math.Round((p.X - OriginX) / (double)SpacingX), Columns),
         Clamp((int)Math.Round((p.Y - OriginY) / (double)SpacingY), Rows));

    public IconPosition PositionOf((int Col, int Row) cell) =>
        new(OriginX + cell.Col * SpacingX, OriginY + cell.Row * SpacingY);

    private static int Clamp(int value, int count) => Math.Max(0, Math.Min(count - 1, value));
}

/// <summary>
/// Hangi simgenin nereye gideceğine karar verir (Explorer'a dokunmaz, bu yüzden test edilebilir).
/// Her kareye tek simge düşer:
///   1) istenen konumlar karelerini alır,
///   2) diğer simgeler kendi yerlerinde kalır,
///   3) karesi dolu çıkanlar (ör. toplamadan sonra boşalan yere konmuş yeni bir dosya ya da küçük ekrana
///      ölçeklenince aynı kareye düşen iki simge) en son, ilk boş karelere dağıtılır.
/// Boş kare araması en sona bırakılır; böylece yer arayan bir simge, yerinde kalacak birinin karesini kapmaz.
/// </summary>
public static class Placement
{
    /// <param name="current">Masaüstünde görünen öğeler ve şu anki konumları (Explorer'ın sırasıyla).</param>
    /// <param name="wanted">Kesin olarak bu konuma gitmesi gereken öğeler.</param>
    /// <param name="keep">Diğer öğelerin kalması gereken yer (verilmezse bulundukları yer).</param>
    /// <returns>Yalnızca yeri değişecek öğeler → yeni konum.</returns>
    public static Dictionary<string, IconPosition> Plan(
        IReadOnlyList<KeyValuePair<string, IconPosition>> current,
        IReadOnlyDictionary<string, IconPosition> wanted,
        IReadOnlyDictionary<string, IconPosition> keep,
        IconGrid grid)
    {
        var claimed = new HashSet<(int, int)>();
        var target = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase);
        var displaced = new List<string>();

        void TryClaim(string path, IconPosition desired)
        {
            var cell = grid.CellOf(desired);
            if (claimed.Add(cell))
                target[path] = grid.Snap ? grid.PositionOf(cell) : desired;
            else
                displaced.Add(path);
        }

        foreach (var item in current)
            if (wanted.TryGetValue(item.Key, out var pos))
                TryClaim(item.Key, pos);

        foreach (var item in current)
            if (!wanted.ContainsKey(item.Key))
                TryClaim(item.Key, keep != null && keep.TryGetValue(item.Key, out var k) ? k : item.Value);

        foreach (var path in displaced)
        {
            var free = FreeCell(grid, claimed);
            claimed.Add(free);
            target[path] = grid.PositionOf(free);
        }

        var changes = new Dictionary<string, IconPosition>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in current)
        {
            var to = target[item.Key];
            if (to.X != item.Value.X || to.Y != item.Value.Y)
                changes[item.Key] = to;
        }
        return changes;
    }

    // Windows gibi yukarıdan aşağı, soldan sağa doldur.
    private static (int, int) FreeCell(IconGrid grid, HashSet<(int, int)> claimed)
    {
        for (var col = 0; col < grid.Columns; col++)
            for (var row = 0; row < grid.Rows; row++)
                if (!claimed.Contains((col, row)))
                    return (col, row);
        return (grid.Columns - 1, grid.Rows - 1); // ekran tamamen doluysa son kare
    }
}
