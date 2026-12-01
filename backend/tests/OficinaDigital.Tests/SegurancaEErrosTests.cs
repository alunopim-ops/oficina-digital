using System.Text.RegularExpressions;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Erros;
using OficinaDigital.Application.Portas;
using OficinaDigital.Application.Servicos;
using OficinaDigital.Domain;
using OficinaDigital.Infrastructure.Seguranca;

namespace OficinaDigital.Tests;

/// <summary>Localiza arquivos do repositório (db/...) a partir da pasta de saída dos testes.</summary>
internal static class Repositorio
{
    public static string Arquivo(params string[] partes)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var caminho = Path.Combine([dir.FullName, .. partes]);
            if (File.Exists(caminho)) return caminho;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Arquivo do repositório não encontrado: " + Path.Combine(partes));
    }
}

public class HashSenhaTests
{
    private readonly HashSenhaPbkdf2 _hash = new();

    [Fact]
    public void Gera_no_formato_esperado_com_salt_de_16_bytes()
    {
        var h = _hash.Gerar("senhaforte123");
        var partes = h.Split('$');
        Assert.Equal(4, partes.Length);
        Assert.Equal("PBKDF2-SHA256", partes[0]);
        Assert.Equal("210000", partes[1]);
        Assert.Equal(16, Convert.FromBase64String(partes[2]).Length);
        Assert.Equal(32, Convert.FromBase64String(partes[3]).Length);
    }

    [Fact]
    public void Verifica_senha_correta_e_rejeita_errada()
    {
        var h = _hash.Gerar("senhaforte123");
        Assert.True(_hash.Verificar("senhaforte123", h));
        Assert.False(_hash.Verificar("senhaforte124", h));
        Assert.False(_hash.Verificar("", h));
    }

    [Fact]
    public void Mesmo_texto_gera_hashes_diferentes() =>
        Assert.NotEqual(_hash.Gerar("senhaforte123"), _hash.Gerar("senhaforte123"));

    [Theory]
    [InlineData("")]
    [InlineData("texto-qualquer")]
    [InlineData("PBKDF2-SHA256$210000$nao-base64$AAAA")]
    [InlineData("PBKDF2-SHA256$1000$knZ1tbbGr+6yhZUiFw4iyQ==$ZpQumQ0wrIhS9UpNE43iw+8gQBkCJHjqIcm7b5ODem4=")]      // iterações fracas
    [InlineData("PBKDF2-SHA256$999999999$knZ1tbbGr+6yhZUiFw4iyQ==$ZpQumQ0wrIhS9UpNE43iw+8gQBkCJHjqIcm7b5ODem4=")] // DoS
    [InlineData("PBKDF2-SHA1$210000$knZ1tbbGr+6yhZUiFw4iyQ==$ZpQumQ0wrIhS9UpNE43iw+8gQBkCJHjqIcm7b5ODem4=")]
    public void Hash_malformado_ou_fraco_nao_valida(string armazenado) =>
        Assert.False(_hash.Verificar("senhaforte123", armazenado));

    [Fact]
    public void Indica_rehash_para_parametros_antigos()
    {
        Assert.False(_hash.PrecisaAtualizar(_hash.Gerar("x")));
        var antigo = "PBKDF2-SHA256$150000$knZ1tbbGr+6yhZUiFw4iyQ==$ZpQumQ0wrIhS9UpNE43iw+8gQBkCJHjqIcm7b5ODem4=";
        Assert.True(_hash.PrecisaAtualizar(antigo));
    }

    /// <summary>
    /// Garante que os hashes do seed (gerados com Node.js crypto.pbkdf2Sync) são
    /// aceitos pela implementação C# com a senha de demonstração.
    /// </summary>
    [Fact]
    public void Hashes_do_seed_conferem_com_a_senha_de_demonstracao()
    {
        var sql = File.ReadAllText(Repositorio.Arquivo("db", "init", "08_seed.sql"));
        var hashes = Regex.Matches(sql, @"'(PBKDF2-SHA256\$[^']+)'").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(3, hashes.Count);
        Assert.All(hashes, h => Assert.True(_hash.Verificar("senhaforte123", h)));
        Assert.All(hashes, h => Assert.False(_hash.PrecisaAtualizar(h)));
    }
}

public class TradutorErroBancoTests
{
    [Theory]
    [InlineData("P0001", 400)]
    [InlineData("P0002", 404)]
    [InlineData("23505", 409)]
    [InlineData("23503", 409)]
    [InlineData("23514", 400)]
    [InlineData("23502", 400)]
    [InlineData("40001", 409)]
    [InlineData("57014", 503)]
    [InlineData("42501", 500)]   // falta de privilégio é erro de configuração, não do usuário
    [InlineData(null, 500)]
    public void Traduz_sqlstate_para_http(string? sqlState, int esperado) =>
        Assert.Equal(esperado, TradutorErroBanco.Traduzir(sqlState, "msg", null).Status);

    [Fact]
    public void Regra_de_negocio_expoe_a_mensagem_do_banco()
    {
        var e = TradutorErroBanco.Traduzir("P0001", "Estoque insuficiente para \"Vela\": disponível 1, solicitado 3", null);
        Assert.Equal("Estoque insuficiente para \"Vela\": disponível 1, solicitado 3", e.Detalhe);
    }

    [Fact]
    public void Violacao_de_restricao_usa_mensagem_amigavel_e_nao_vaza_detalhes()
    {
        var e = TradutorErroBanco.Traduzir("23505", "duplicate key value violates unique constraint \"uq_clientes_documento\"", "uq_clientes_documento");
        Assert.Equal("Já existe um cliente com este CPF/CNPJ.", e.Detalhe);

        var desconhecida = TradutorErroBanco.Traduzir("23514", "new row for relation \"x\" violates check constraint \"ck_x\"", "ck_x");
        Assert.DoesNotContain("relation", desconhecida.Detalhe);

        var interno = TradutorErroBanco.Traduzir("XX000", "internal error at pg_foo.c:123", null);
        Assert.DoesNotContain("pg_foo", interno.Detalhe);
    }

    [Fact]
    public void Mensagem_longa_e_truncada()
    {
        var e = TradutorErroBanco.Traduzir("P0001", new string('x', 1000), null);
        Assert.Equal(300, e.Detalhe.Length);
    }
}

public class StatusOsTests
{
    [Theory]
    [InlineData("aberta", "em_andamento", true)]
    [InlineData("aberta", "concluida", false)]
    [InlineData("em_andamento", "aguardando_peca", true)]
    [InlineData("concluida", "entregue", true)]
    [InlineData("concluida", "em_andamento", true)]
    [InlineData("entregue", "em_andamento", false)]
    [InlineData("cancelada", "aberta", false)]
    [InlineData(null, "aberta", false)]
    public void Transicoes(string? de, string para, bool esperado) =>
        Assert.Equal(esperado, StatusOs.TransicaoValida(de, para));

    /// <summary>A máquina de estados do C# precisa ser idêntica à de fn_transicao_status_valida.</summary>
    [Fact]
    public void Transicoes_iguais_as_do_banco()
    {
        var sql = File.ReadAllText(Repositorio.Arquivo("db", "init", "02_funcoes_base.sql"));
        var regras = Regex.Matches(sql, @"WHEN '(\w+)'\s+THEN p_para IN \(([^)]*)\)");
        Assert.Equal(4, regras.Count);

        var doBanco = new HashSet<(string, string)>();
        foreach (Match m in regras)
            foreach (Match destino in Regex.Matches(m.Groups[2].Value, @"'(\w+)'"))
                doBanco.Add((m.Groups[1].Value, destino.Groups[1].Value));

        var doDominio = StatusOs.Todos
            .SelectMany(de => StatusOs.Proximos(de).Select(para => (de, para)))
            .ToHashSet();

        Assert.Equal(doBanco.OrderBy(x => x), doDominio.OrderBy(x => x));
    }
}

public class ServicoSincronizacaoTests
{
    private sealed class RepositorioFalso(Func<OperacaoSync, ResultadoOperacaoSync> aplicar) : IRepositorioSincronizacao
    {
        public List<Guid> Aplicadas { get; } = [];

        public Task<ResultadoOperacaoSync> AplicarAsync(OperacaoSync op, UsuarioAutenticado u, CancellationToken ct)
        {
            Aplicadas.Add(op.Id!.Value);
            return Task.FromResult(aplicar(op));
        }
    }

    private static readonly UsuarioAutenticado Mecanico = new(3, "mecanico@oficina.local", "Mecânico", Perfis.Mecanico);

    private static OperacaoSync Op(string status) =>
        new(Guid.NewGuid(), TiposOperacaoSync.Status, 1, status, null, null, null, DateTimeOffset.UtcNow);

    [Fact]
    public async Task Operacao_invalida_e_rejeitada_sem_ir_ao_banco()
    {
        var repo = new RepositorioFalso(op => new(op.Id, true, true, false, null));
        var servico = new ServicoSincronizacao(repo);

        var r = await servico.ProcessarAsync([Op("entregue"), Op("em_andamento")], Mecanico, default);

        Assert.False(r[0].Sucesso);
        Assert.True(r[0].Definitivo);
        Assert.True(r[1].Sucesso);
        Assert.Single(repo.Aplicadas);
    }

    [Fact]
    public async Task Falha_temporaria_interrompe_o_lote_preservando_a_ordem()
    {
        var chamadas = 0;
        var repo = new RepositorioFalso(op => ++chamadas == 2
            ? new(op.Id, false, false, false, "banco fora")
            : new(op.Id, true, true, false, null));
        var servico = new ServicoSincronizacao(repo);

        var r = await servico.ProcessarAsync([Op("em_andamento"), Op("aguardando_peca"), Op("em_andamento"), Op("concluida")], Mecanico, default);

        Assert.True(r[0].Sucesso);
        Assert.False(r[1].Definitivo);
        Assert.All(r.Skip(2), x => Assert.False(x.Definitivo));
        Assert.Equal(2, repo.Aplicadas.Count);
    }
}
