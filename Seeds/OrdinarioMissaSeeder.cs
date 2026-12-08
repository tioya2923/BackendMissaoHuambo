using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MissaoBackend.Data;
using MissaoBackend.Models;
using MissaoBackend.Utils;

namespace MissaoBackend.Seeds;

/// <summary>
/// "Ordinário da Missa" (edição da Conferência Episcopal Portuguesa / Secretariado Nacional de Liturgia) como um
/// tópico do Catecismo em Português, a seguir às Orações: uma lista simples de textos (Seeds/OrdinarioMissa.json),
/// pela ordem do livro. As rubricas vêm entre parênteses; o texto dito vem como está no livro.
///
/// Fica um tópico com textos directos (e não com subtópicos) porque as versões da app já instaladas só sabem abrir
/// subtópicos no Compêndio; assim aparece em todas as versões.
///
/// Só escreve na primeira vez (ou quando a VersaoActual sobe): depois disso as edições feitas no painel de
/// administração são respeitadas.
/// </summary>
public static class OrdinarioMissaSeeder
{
    private const string ResourceName = "MissaoBackend.Seeds.OrdinarioMissa.json";
    private const string TituloTopico = "Ordinário da Missa";
    private const string ChaveVersao = "OrdinarioMissa.Versao";
    private const int VersaoActual = 2;                    // 2: «Vos fizestes», «Lembrai-Vos»

    private sealed class EntradaJson
    {
        public string Titulo { get; set; } = string.Empty;
        public string Texto { get; set; } = string.Empty;
    }

    public static async Task SeedAsync(AppDbContext db)
    {
        var idiomaId = await db.Idiomas.Where(i => i.Codigo == "pt").Select(i => i.Id).FirstOrDefaultAsync();
        if (idiomaId == 0) return;

        var slugTopico = SlugHelper.Slugify(TituloTopico);
        var topico = await db.CatecismoPtTopicos
            .FirstOrDefaultAsync(t => t.IdiomaId == idiomaId && t.ParentId == null && t.Slug == slugTopico);
        var registoVersao = await db.ConfiguracaoSistema.FirstOrDefaultAsync(c => c.Chave == ChaveVersao);
        var versaoGuardada = int.TryParse(registoVersao?.Valor, out var v) ? v : 0;

        if (topico != null && versaoGuardada >= VersaoActual) return;

        await using var stream = typeof(OrdinarioMissaSeeder).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Recurso do Ordinário da Missa não encontrado: {ResourceName}.");
        var entradas = await JsonSerializer.DeserializeAsync<List<EntradaJson>>(
            stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("O Ordinário da Missa não contém dados válidos.");
        if (entradas.Count == 0 || entradas.Any(e => string.IsNullOrWhiteSpace(e.Titulo) || string.IsNullOrWhiteSpace(e.Texto)))
            throw new InvalidDataException("O Ordinário da Missa tem textos vazios.");

        if (topico == null)
        {
            topico = new CatecismoPtTopico { Titulo = TituloTopico, Slug = slugTopico, IdiomaId = idiomaId };
            db.CatecismoPtTopicos.Add(topico);
        }
        else
        {
            var antigos = await db.CatecismosPt.Where(c => c.CatecismoPtTopicoId == topico.Id).OrderBy(c => c.Id).ToListAsync();
            // versão nova com os mesmos textos pela mesma ordem: corrige-os no mesmo registo (a app guarda os Ids)
            if (antigos.Count == entradas.Count && antigos.Zip(entradas).All(p => p.First.Titulo == p.Second.Titulo))
            {
                foreach (var (antigo, e) in antigos.Zip(entradas)) antigo.Texto = e.Texto;
                registoVersao ??= db.ConfiguracaoSistema.Add(new ConfiguracaoSistema { Chave = ChaveVersao }).Entity;
                registoVersao.Valor = VersaoActual.ToString();
                await db.SaveChangesAsync();
                Console.WriteLine($"✓ Ordinário da Missa: {entradas.Count} textos actualizados.");
                return;
            }
            db.CatecismosPt.RemoveRange(antigos);          // mudou a estrutura: troca os textos deste tópico (e só estes)
        }

        // pela ordem do livro: os Ids (e portanto a ordem de apresentação) seguem a ordem do ficheiro
        var usados = new HashSet<string>();
        foreach (var e in entradas)
        {
            var baseSlug = SlugHelper.Slugify(e.Titulo);
            var slug = baseSlug;
            for (var n = 2; !usados.Add(slug); n++) slug = $"{baseSlug}-{n}";
            topico.CatecismosPt.Add(new CatecismoPt { Titulo = e.Titulo, Texto = e.Texto, Slug = slug, IdiomaId = idiomaId });
        }

        if (registoVersao == null)
            db.ConfiguracaoSistema.Add(new ConfiguracaoSistema { Chave = ChaveVersao, Valor = VersaoActual.ToString() });
        else
            registoVersao.Valor = VersaoActual.ToString();

        await db.SaveChangesAsync();                       // tudo de uma vez: ou fica completo ou não fica nada
        Console.WriteLine($"✓ Ordinário da Missa: {entradas.Count} textos no Catecismo em Português.");
    }
}
