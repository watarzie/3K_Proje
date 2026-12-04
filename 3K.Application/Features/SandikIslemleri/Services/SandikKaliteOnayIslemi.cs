using _3K.Application.Features.SandikIslemleri.DTOs;
using _3K.Core.Entities;
using _3K.Core.Enums;
using _3K.Core.Helpers;
using _3K.Core.Interfaces;
using _3K.Core.Models;

namespace _3K.Application.Features.SandikIslemleri.Services
{
    /// <summary>
    /// Kalite onayı yazımı (tekil ve toplu onay aynı adımları kullanır). Sandıkların Kapandı olduğunu çağıran denetler;
    /// transaction sınırını handler yönetir. Geçerli onayı olan sandığa yeni kayıt yazılmaz; açık ama bayat (sandık
    /// açılıp yeniden kapanmış) kayıt "geçersizleşti" ile kapatılır, sonra yeni kayıt eklenir.
    /// </summary>
    internal sealed class SandikKaliteOnayIslemi(IUnitOfWork unitOfWork)
    {
        /// <summary>Bir sandıkta tek açık onay; eşzamanlı ikinci onay bu kısmi benzersiz indekse takılır.</summary>
        public const string AktifOnayIndeksi = "IX_SandikKaliteOnaylari_SandikId_Aktif";

        public async Task<SandikKaliteOnaySonucDto> OnaylaAsync(
            IReadOnlyCollection<Sandik> sandiklar, int kullaniciId, bool toplu, CancellationToken cancellationToken)
        {
            var repo = unitOfWork.GetRepository<SandikKaliteOnayi>();
            var sandikIdleri = sandiklar.Select(s => s.Id).ToList();
            var aciklar = (await repo.FindAsync(o =>
                    o.SandikId.HasValue && sandikIdleri.Contains(o.SandikId.Value) && o.KaldirmaTarihi == null))
                .ToList();

            // Onay anı, çağıranın aldığı sandık kilidinden sonra alınır (commit sonrası uzlaştırmanın kesimiyle sıralanır).
            var simdi = TurkeyTime.Now;
            var zatenOnayli = 0;
            var bayatKapandi = false;
            var onaylanacaklar = new List<Sandik>();
            foreach (var sandik in sandiklar)
            {
                var sandiginAciklari = aciklar.Where(o => o.SandikId == sandik.Id).ToList();
                if (sandiginAciklari.Any(o => SandikKaliteOnayKurali.GecerliMi(o, sandik)))
                {
                    zatenOnayli++;
                    continue;
                }

                foreach (var bayat in sandiginAciklari)
                {
                    SandikKaliteOnayKurali.Kapat(bayat, SandikKaliteOnayKaldirmaTuru.Gecersizlesti, kullaniciId, simdi);
                    repo.Update(bayat);
                    bayatKapandi = true;
                }
                onaylanacaklar.Add(sandik);
            }

            if (onaylanacaklar.Count == 0)
                return new SandikKaliteOnaySonucDto { ZatenOnayliSayisi = zatenOnayli };

            // Bayat kaydın kapanışı önce yazılır: aynı sandığın yeni açık kaydı kısmi benzersiz indekse ancak o zaman
            // sığar (tek kaydetmede komut sırası filtreli indeks için garanti değildir). İkisi aynı transaction'dadır.
            if (bayatKapandi)
                await unitOfWork.SaveChangesAsync(cancellationToken);

            // Onaylanan sandıkların malzeme satırları (C-19) bu transaction'da okunur ve sayısı harekete yazılır. Okuma
            // yarış korumasıdır: malzeme kaydı da onay tablosunu okur; aynı sandığa eşzamanlı onay ile malzeme yazımından
            // (danışma kilidini bekleyenin anlık görüntüsü kilitten öncedir) sonra commit eden Serializable denetimiyle
            // 409 alır. Böylece onay, onaylanırken değişen bir malzeme listesiyle kalmaz.
            var onaylananIdler = onaylanacaklar.Select(s => s.Id).ToList();
            var malzemeSayilari = (await unitOfWork.GetRepository<SandikMalzemeKullanimi>()
                    .FindAsync(m => onaylananIdler.Contains(m.SandikId)))
                .GroupBy(m => m.SandikId)
                .ToDictionary(g => g.Key, g => g.Count());

            // Onaylar ve hareket kayıtları tek kaydetmede yazılır (toplu onayda sandık başına ayrı kaydetme yok).
            var hareketRepo = unitOfWork.GetRepository<HareketGecmisi>();
            foreach (var sandik in onaylanacaklar)
            {
                await repo.AddAsync(new SandikKaliteOnayi
                {
                    ProjeId = sandik.ProjeId,
                    SandikId = sandik.Id,
                    SandikNo = sandik.SandikNo,
                    KapanmaTarihi = sandik.KapanmaTarihi,
                    OnaylayanKullaniciId = kullaniciId,
                    OnayTarihi = simdi
                });
                await hareketRepo.AddAsync(new HareketGecmisi
                {
                    ProjeId = sandik.ProjeId,
                    KullaniciId = kullaniciId,
                    Tarih = simdi,
                    ReferansTipi = "Sandik",
                    ReferansId = sandik.Id.ToString(),
                    ReferansMetni = $"No: {sandik.SandikNo}",
                    Islem = toplu ? "Toplu Sandık Kalite Onayı" : "Sandık Kalite Onayı",
                    Aciklama = $"Sandık {sandik.SandikNo} kalite kontrolden onaylandı." +
                        (malzemeSayilari.TryGetValue(sandik.Id, out var malzemeSayisi) ? $" Malzeme: {malzemeSayisi} kalem." : string.Empty)
                });
            }
            await unitOfWork.SaveChangesAsync(cancellationToken);

            return new SandikKaliteOnaySonucDto { OnaylananSayisi = onaylanacaklar.Count, ZatenOnayliSayisi = zatenOnayli };
        }
    }
}
