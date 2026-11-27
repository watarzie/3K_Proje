namespace _3K.Infrastructure.Services.GridNakliye;

/// <summary>Araç ve şoför listelerinin ortak arama yardımcısı.</summary>
internal static class NakliyeTanimSorgusu
{
    /// <summary>Kullanıcının yazdığı metni ILIKE deseninde düz metin yapar (%, _ ve \ joker sayılmaz).</summary>
    public static string IcerenDesen(string metin) =>
        "%" + metin.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
