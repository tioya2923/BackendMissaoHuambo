using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MissaoBackend.Data;
using MissaoBackend.Models;
using MissaoBackend.Utils;

namespace MissaoBackend.Seeds;

/// <summary>
/// Catecismo e orações em Ngangela, a partir do documento fornecido pela missão (Seeds/CatecismoNgangela.json).
/// Estrutura: tópicos (itens do índice) → subtópicos (itens com recuo no índice) → textos (título + texto).
/// Os textos são os do documento, sem alterações. Só corre quando o idioma ainda não tem conteúdo,
/// por isso não volta a escrever por cima do que o painel de administração já tenha alterado.
/// </summary>
public static class CatecismoNgangelaSeeder
{
    private const string ResourceName = "MissaoBackend.Seeds.CatecismoNgangela.json";
    public const string CodigoIdioma = "ngl";
    private const string NomeIdioma = "Ngangela";

    private sealed class EntradaJson
    {
        public string Titulo { get; set; } = string.Empty;
        public string Texto { get; set; } = string.Empty;
    }

    private sealed class SubTopicoJson
    {
        public string Titulo { get; set; } = string.Empty;
        public List<EntradaJson> Entradas { get; set; } = new();
    }

    private sealed class TopicoJson
    {
        public string Titulo { get; set; } = string.Empty;
        public List<EntradaJson> Entradas { get; set; } = new();
        public List<SubTopicoJson> Subtopicos { get; set; } = new();
    }

    public static async Task SeedAsync(AppDbContext db)
    {
        var idioma = await db.Idiomas.FirstOrDefaultAsync(i => i.Codigo == CodigoIdioma);
        if (idioma == null)
        {
            var proximaOrdem = (await db.Idiomas.MaxAsync(i => (int?)i.Ordem) ?? 0) + 1;
            idioma = new Idioma { Codigo = CodigoIdioma, Nome = NomeIdioma, Ordem = proximaOrdem, Ativo = true };
            db.Idiomas.Add(idioma);
            await db.SaveChangesAsync();
            Console.WriteLine($"✓ Idioma '{NomeIdioma}' criado.");
        }

        if (await db.CatecismoPtTopicos.AnyAsync(t => t.IdiomaId == idioma.Id)
            || await db.CatecismosPt.AnyAsync(c => c.IdiomaId == idioma.Id))
            return;

        await using var stream = typeof(CatecismoNgangelaSeeder).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Recurso do catecismo Ngangela não encontrado: {ResourceName}.");
        var topicos = await JsonSerializer.DeserializeAsync<List<TopicoJson>>(
            stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("O catecismo Ngangela não contém dados válidos.");

        var totalEntradas = 0;
        var totalSubtopicos = 0;

        // Um tópico de cada vez, pela ordem do índice, para os Ids (e a ordem de apresentação) seguirem o índice.
        foreach (var t in topicos)
        {
            var topico = NovoTopico(t.Titulo, idioma.Id, null);
            AdicionarEntradas(topico, t.Entradas, idioma.Id);
            totalEntradas += t.Entradas.Count;

            foreach (var s in t.Subtopicos)
            {
                var sub = NovoTopico(s.Titulo, idioma.Id, null);
                AdicionarEntradas(sub, s.Entradas, idioma.Id);
                topico.SubTopicos.Add(sub);
                totalEntradas += s.Entradas.Count;
                totalSubtopicos++;
            }

            db.CatecismoPtTopicos.Add(topico);
            await db.SaveChangesAsync();
        }

        Console.WriteLine($"✓ Catecismo Ngangela: {topicos.Count} tópicos, {totalSubtopicos} subtópicos e {totalEntradas} textos adicionados.");
    }

    private static CatecismoPtTopico NovoTopico(string titulo, int idiomaId, int? parentId) => new()
    {
        Titulo = titulo,
        Slug = SlugHelper.Slugify(titulo),
        IdiomaId = idiomaId,
        ParentId = parentId,
    };

    private static void AdicionarEntradas(CatecismoPtTopico topico, List<EntradaJson> entradas, int idiomaId)
    {
        var usados = new HashSet<string>();
        foreach (var e in entradas)
        {
            var baseSlug = SlugHelper.Slugify(e.Titulo);
            var slug = baseSlug;
            for (var n = 2; !usados.Add(slug); n++) slug = $"{baseSlug}-{n}";

            topico.CatecismosPt.Add(new CatecismoPt
            {
                Titulo = e.Titulo,
                Texto = e.Texto,
                Slug = slug,
                IdiomaId = idiomaId,
            });
        }
    }
}
