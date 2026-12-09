namespace _3K.Core.Interfaces;

/// <summary>
/// Proje sandık malzeme raporu (R-09): sandık sandık malzeme listesi ve malzeme + birim bazında proje toplamı. PDF ve
/// Excel aynı içeriği aynı sırayla yazar. Proje yoksa <c>KayitBulunamadiException</c>.
/// </summary>
public interface ISandikMalzemeRaporService
{
    Task<byte[]> PdfOlusturAsync(int projeId, CancellationToken cancellationToken);

    Task<byte[]> ExcelOlusturAsync(int projeId, CancellationToken cancellationToken);
}
