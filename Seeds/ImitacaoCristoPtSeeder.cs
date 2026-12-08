using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MissaoBackend.Data;
using MissaoBackend.Models;
using MissaoBackend.Utils;

namespace MissaoBackend.Seeds;

/// <summary>
/// "Imitação de Cristo" (Tomás de Kémpis), em português europeu, como um tópico do Catecismo em Português, a seguir
/// ao Ordinário da Missa: um texto por capítulo dos quatro livros e a exortação que abre o quarto, com as notas no
/// fim de cada texto (Seeds/ImitacaoCristoPt.json). Lista simples, sem subtópicos, para abrir em todas as versões
/// da app.
///
/// Só escreve na primeira vez (ou quando a VersaoActual sobe): depois disso o que o administrador alterar ou apagar
/// é respeitado.
/// </summary>
public static class ImitacaoCristoPtSeeder
{
    private const string ResourceName = "MissaoBackend.Seeds.ImitacaoCristoPt.json";
    private const string TituloTopico = "Imitação de Cristo";
    private const string ChaveVersao = "ImitacaoCristoPt.Versao";
    private const int VersaoActual = 3;                    // 3: maiúsculas nos pronomes de Deus, Jesus e Maria

    private sealed class EntradaJson
    {
        public string Titulo { get; set; } = string.Empty;
        public string Texto { get; set; } = string.Empty;
    }

    public static async Task SeedAsync(AppDbContext db)
    {
        var idiomaId = await db.Idiomas.Where(i => i.Codigo == "pt").Select(i => i.Id).FirstOrDefaultAsync();
        if (idiomaId == 0) return;

        var registoVersao = await db.ConfiguracaoSistema.FirstOrDefaultAsync(c => c.Chave == ChaveVersao);
        if (int.TryParse(registoVersao?.Valor, out var versaoGuardada) && versaoGuardada >= VersaoActual) return;

        await using var stream = typeof(ImitacaoCristoPtSeeder).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Recurso não encontrado: {ResourceName}.");
        var entradas = await JsonSerializer.DeserializeAsync<List<EntradaJson>>(
            stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("A Imitação de Cristo não contém dados válidos.");
        if (entradas.Count == 0 || entradas.Any(e => string.IsNullOrWhiteSpace(e.Titulo) || string.IsNullOrWhiteSpace(e.Texto)))
            throw new InvalidDataException("A Imitação de Cristo tem textos vazios.");

        var slugTopico = SlugHelper.Slugify(TituloTopico);
        var topico = await db.CatecismoPtTopicos
            .FirstOrDefaultAsync(t => t.IdiomaId == idiomaId && t.ParentId == null && t.Slug == slugTopico);
        var existentes = new List<CatecismoPt>();
        if (topico == null)
        {
            topico = new CatecismoPtTopico { Titulo = TituloTopico, Slug = slugTopico, IdiomaId = idiomaId };
            db.CatecismoPtTopicos.Add(topico);
        }
        else
        {
            existentes = await db.CatecismosPt.Where(c => c.CatecismoPtTopicoId == topico.Id).ToListAsync();
        }

        // pela ordem do livro: os Ids (e portanto a ordem de apresentação) seguem a ordem do ficheiro.
        // Numa versão nova, o texto é actualizado no mesmo registo: a app guarda os Ids que já abriu.
        foreach (var e in entradas)
        {
            // sem distinguir maiúsculas: um título pode mudar só nisso (a 3 passou "a ele" a "a Ele")
            var existente = existentes.FirstOrDefault(c => string.Equals(c.Titulo, e.Titulo, StringComparison.OrdinalIgnoreCase));
            if (existente != null) { existente.Titulo = e.Titulo; existente.Texto = e.Texto; }
            else topico.CatecismosPt.Add(new CatecismoPt { Titulo = e.Titulo, Texto = e.Texto, Slug = SlugHelper.Slugify(e.Titulo), IdiomaId = idiomaId });
        }

        if (registoVersao == null)
            db.ConfiguracaoSistema.Add(new ConfiguracaoSistema { Chave = ChaveVersao, Valor = VersaoActual.ToString() });
        else
            registoVersao.Valor = VersaoActual.ToString();

        await db.SaveChangesAsync();                       // tudo de uma vez: ou fica completo ou não fica nada
        Console.WriteLine($"✓ Imitação de Cristo: {entradas.Count} textos no Catecismo em Português.");
    }
}
