using Microsoft.EntityFrameworkCore;
using MissaoBackend.Data;
using MissaoBackend.Models;
using MissaoBackend.Utils;

namespace MissaoBackend.Seeds;

// Cânticos em Português acrescentados um a um. Cada lote é inserido uma única vez: depois disso, o que o
// administrador alterar ou apagar é respeitado.
public static class CanticosNovosSeeder
{
    private const string ChaveLote = "CanticosNovos.2026-12-08";

    public static async Task SeedAsync(AppDbContext db)
    {
        if (await db.ConfiguracaoSistema.AnyAsync(c => c.Chave == ChaveLote)) return;

        var idiomaPtId = await db.Idiomas.Where(i => i.Codigo == "pt").Select(i => i.Id).FirstOrDefaultAsync();
        if (idiomaPtId == 0) return;

        var topicos = await db.Topicos.Where(t => t.IdiomaId == idiomaPtId).ToListAsync();
        var novos = 0;
        foreach (var (titulo, topicoNome, letra) in Lote)
        {
            var topico = topicos.FirstOrDefault(t => t.Nome.Equals(topicoNome, StringComparison.OrdinalIgnoreCase));
            if (topico is null) return;   // sem o tópico, tenta de novo no próximo arranque

            var slug = SlugHelper.Slugify(titulo);
            if (await db.Canticos.AnyAsync(c => c.IdiomaId == idiomaPtId && c.Slug == slug)) continue;

            db.Canticos.Add(new Cantico
            {
                Titulo = titulo,
                Slug = slug,
                Letra = letra.ReplaceLineEndings("\n"),
                TopicoId = topico.Id,
                IdiomaId = idiomaPtId
            });
            novos++;
        }

        db.ConfiguracaoSistema.Add(new ConfiguracaoSistema { Chave = ChaveLote, Valor = "1" });
        await db.SaveChangesAsync();
        if (novos > 0) Console.WriteLine($"✓ {novos} cânticos PT novos adicionados.");
    }

    private static readonly (string Titulo, string Topico, string Letra)[] Lote =
    [
        ("Sempre que comungamos", "Comunhão",
            """
            Sempre que comungamos
            Deve haver entre nós
            Mais união, mais alegria (bis)
            E mais amor

            1. Comunhão quer dizer união entre nós
            Mas depois deste Pão
            Quem acolhe o seu irmão
            Sempre sempre

            2. Comunhão quer dizer partilhar o amor
            Mas depois deste Pão
            Quem ama o seu irmão
            Sempre sempre

            3. Comunhão quer dizer o começo do amor
            Mas depois deste Pão
            Quem procura o seu irmão
            Sempre sempre

            4. Comunhão quer dizer abraçar o irmão
            Mas depois deste Pão
            Quem ama o inimigo
            Sempre sempre
            """),

        ("Deus e Senhor", "Ofertório",
            """
            1. Deus e Senhor
            Que nos criastes:
            Destes vida ao pó da terra
            o amor de nossos pais abençoastes

            2. E Vossos filhos nos quisestes,
            ao Céu nos destinastes
            foi por Cristo a quem nos unistes,
            n’Ele ao homem divinizastes

            3. Exulte jubilosa a nossa voz humilde
            e ao Senhor dêem glória as obras do nosso dia.
            Juntem-se a nós as criaturas da terra
            e as do Céu em doce melodia

            4. No Altar do Cordeiro Divino
            a nossa pequenina hóstia vamos depor.
            Como nós é pobrezinha
            Mas tem valor infinito no Senhor.

            5. Doação comum de todos nós
            é o pão e o vinho do Altar.
            Tudo quanto em nós existe
            Totalmente ao Senhor se há-de dar.

            6. Há flores junto da nossa oferta
            por entre velas a arder.
            Em nossa alma há flores de pureza:
            Queremos conservá-la até morrer.
            """),
    ];
}
