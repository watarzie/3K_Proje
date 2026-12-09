using Microsoft.Extensions.Logging.Abstractions;
using _3K.Core.Common;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Infrastructure.Data;
using _3K.Infrastructure.Repositories;
using _3K.Infrastructure.Services;

namespace _3K.Application.Tests;

/// <summary>
/// Proje sandık listesi (<c>GET api/sandik/{projeId}/sandiklar</c>) raporlarla aynı doğal numara sırasındadır:
/// 1, 2, 10, 10A, B. Numara metin olarak saklandığı için veritabanının metin sırası (1, 10, 10A, 2, B) kullanılmaz.
/// </summary>
public sealed class SandikListesiSiralamaTests
{
    [Fact]
    public void DogalSira_RakamlarSayiGibi_HarfEkiSonra_HarfliNumaraEnSonda()
    {
        string[] numaralar = ["B", "10A", "2", "10", "1"];

        Assert.Equal(["1", "2", "10", "10A", "B"], numaralar.OrderBy(x => x, SandikNumarasiComparer.Instance));
        Assert.Equal(["1", "2", "10", "10A", "B"], numaralar.Reverse().OrderBy(x => x, SandikNumarasiComparer.Instance));
    }

    [PostgresRaporFact, Trait("Category", "Postgres")]
    public async Task Postgres_ProjeSandiklari_DogalNumaraSirasinda_BaskaProjeGelmez()
    {
        await FinansPostgresTests.InDatabase(async options =>
        {
            await using var db = new AppDbContext(options);
            db.Projeler.AddRange(
                new Proje { Id = 500, ProjeNo = "PA-500", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal },
                new Proje { Id = 501, ProjeNo = "PA-501", Musteri = "M", ProjeTipiId = (int)ProjeTipi.Normal });
            // Ekleme ve Id sırası doğal sıradan farklıdır; veritabanının metin sırası 1, 10, 10A, 2, B olurdu.
            db.Sandiklar.AddRange(
                new Sandik { Id = 701, ProjeId = 500, SandikNo = "B", DurumId = (int)SandikDurum.Hazirlaniyor },
                new Sandik { Id = 702, ProjeId = 500, SandikNo = "10A", DurumId = (int)SandikDurum.Hazirlaniyor },
                new Sandik { Id = 703, ProjeId = 500, SandikNo = "10", DurumId = (int)SandikDurum.Kapandi },
                new Sandik { Id = 704, ProjeId = 500, SandikNo = "2", DurumId = (int)SandikDurum.Hazirlaniyor },
                new Sandik { Id = 705, ProjeId = 500, SandikNo = "1", DurumId = (int)SandikDurum.Sevkedildi },
                new Sandik { Id = 706, ProjeId = 501, SandikNo = "0", DurumId = (int)SandikDurum.Hazirlaniyor });
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            using var uow = new UnitOfWork(db, NullLogger<UnitOfWork>.Instance);
            var sandiklar = (await new SandikService(uow, db).GetProjeSandiklariAsync(500)).ToList();

            Assert.Equal(["1", "2", "10", "10A", "B"], sandiklar.Select(s => s.SandikNo));
            Assert.Equal([705, 704, 703, 702, 701], sandiklar.Select(s => s.Id));
        });
    }
}
