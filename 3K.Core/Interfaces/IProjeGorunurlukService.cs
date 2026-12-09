using _3K.Core.Models;

namespace _3K.Core.Interfaces;

/// <summary>
/// İstekteki kullanıcının proje görünürlük kapsamı (Madde 2, Y-18). <c>proje-tum-projeler</c> R olan kullanıcı bütün
/// projeleri, olmayan yalnız müdürü kendisi olan projeleri görür. Kapsam istek içinde bir kez okunur ve
/// okunduğu kullanıcıya bağlıdır. Oturumsuz çağrıda kapsam boştur (kapalı başarısız); arka plan işi bu servisi çağırmaz,
/// kapsam gerekiyorsa açıkça <see cref="ProjeGorunurlukKapsami.Tumu"/> (sistem kapsamı) verir. Görünürlük kapısı (Faz 5,
/// Y-21), çeki yüklemesi, proje müdürü seçenekleri ve (Faz 6) liste süzgeci bu servisi kullanır.
/// </summary>
public interface IProjeGorunurlukService
{
    Task<ProjeGorunurlukKapsami> KapsamAsync(CancellationToken cancellationToken = default);
}
