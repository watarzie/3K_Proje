namespace _3K.Core.Interfaces;

/// <summary>
/// Sandık başına kalite onayı kilidi (transaction düzeyi, commit/rollback ile bırakılır). Onay yazan komutlar (onay, toplu
/// onay, kaldırma, sevk sonrası düzeltmeye açma ve sandık silmedeki düşürme) ile içerik değişikliğinden sonra onayı
/// kapatan commit sonrası uzlaştırma aynı sandıkta birbirini bekler: commit edilmemiş bir onay uzlaştırmanın gözünden
/// kaçmaz, uzlaştırmadan sonra verilen onay da onun kesiminden sonraya düşer. Grid/3K iş transaction'ı bu kilidi almaz.
/// Sandıklar kimlik sırasıyla kilitlenir (kilitlenme olmaz). Açık transaction gerektirir.
/// </summary>
public interface ISandikKaliteOnayKilidi
{
    Task KilitleAsync(IEnumerable<int> sandikIdleri, CancellationToken cancellationToken);
}
