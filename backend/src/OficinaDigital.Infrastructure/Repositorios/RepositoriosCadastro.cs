using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Portas;
using OficinaDigital.Domain.Estoque;
using OficinaDigital.Infrastructure.Banco;

namespace OficinaDigital.Infrastructure.Repositorios;

public sealed class RepositorioUsuarios(BancoDados banco) : IRepositorioUsuarios
{
    public async Task<Credenciais?> ObterCredenciaisAsync(string email, CancellationToken ct) =>
        await banco.TransacaoAsync("login", async (c, t) =>
        {
            // A API não lê senha_hash diretamente: usa a função SECURITY DEFINER.
            await using var cmd = BancoDados.Comando(c, t,
                "SELECT id, nome, email, perfil, ativo, senha_hash FROM fn_credenciais_usuario(@email)", ("email", email));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            return new Credenciais(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.GetString(5));
        }, ct);

    public async Task<(bool Ativo, string Perfil)?> SituacaoAsync(long id, CancellationToken ct) =>
        await banco.TransacaoAsync("consulta", async (c, t) =>
        {
            await using var cmd = BancoDados.Comando(c, t, "SELECT ativo, perfil FROM usuarios WHERE id = @id", ("id", id));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? (r.GetBoolean(0), r.GetString(1)) : ((bool, string)?)null;
        }, ct);

    public Task AtualizarHashAsync(long id, string hash, string autor, CancellationToken ct) =>
        banco.ExecutarAsync(autor, "UPDATE usuarios SET senha_hash = @hash WHERE id = @id", ct, ("hash", hash), ("id", id));

    public async Task<string> ListarAsync(string? perfil, bool somenteAtivos, CancellationToken ct) =>
        // vw_usuarios: sem hashes; informa se há PIN e se ele está bloqueado.
        // nome = nome civil (cadastro); nome_exibicao = nome social, se houver.
        await banco.JsonAsync("consulta", Sql.Lista("""
            SELECT id, nome, nome_social, nome_exibicao, email, perfil, ativo, criado_em, tem_pin, pin_bloqueado_ate
              FROM vw_usuarios
             WHERE (@perfil::text IS NULL OR perfil = @perfil::text)
               AND (NOT @somente_ativos OR ativo)
            """, "t.nome_exibicao"), ct, ("perfil", perfil), ("somente_ativos", somenteAtivos)) ?? "[]";

    public Task<long> CriarAsync(UsuarioRequisicao r, string hash, string? hashPin, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.EscalarAsync<long>(Sql.Autor(autor), """
            INSERT INTO usuarios (nome, nome_social, email, senha_hash, perfil, ativo, pin_hash)
            VALUES (@nome, @nome_social::text, @email, @hash, @perfil, @ativo, @pin::text)
            RETURNING id
            """, ct, ("nome", r.Nome), ("nome_social", r.NomeSocial), ("email", r.Email), ("hash", hash), ("perfil", r.Perfil),
            ("ativo", r.Ativo ?? true), ("pin", hashPin));

    public async Task<bool> AtualizarAsync(long id, UsuarioRequisicao r, string? hash, string? hashPin, UsuarioAutenticado autor, CancellationToken ct)
    {
        // senha_hash e pin_hash só entram no SET quando há valor novo. Não dá para usar
        // "coalesce(@hash, senha_hash)": ler a coluna exige SELECT nela, e o papel
        // oficina_app não tem esse privilégio (de propósito).
        var sql = "UPDATE usuarios SET nome = @nome, nome_social = @nome_social::text, email = @email, perfil = @perfil, ativo = @ativo"
                  + (hash is null ? "" : ", senha_hash = @hash")
                  + (hashPin is null ? "" : ", pin_hash = @pin")
                  + " WHERE id = @id";
        return await banco.TransacaoAsync(Sql.Autor(autor), async (c, t) =>
        {
            await using var cmd = BancoDados.Comando(c, t, sql,
                ("nome", r.Nome), ("nome_social", r.NomeSocial), ("email", r.Email), ("perfil", r.Perfil), ("ativo", r.Ativo ?? true),
                ("hash", hash), ("pin", hashPin), ("id", id));
            var alterou = await cmd.ExecuteNonQueryAsync(ct) > 0;
            if (alterou && hashPin is not null)
            {
                // PIN novo desbloqueia o ponto (mesma transação).
                await using var zerar = BancoDados.Comando(c, t, "SELECT fn_zerar_falhas_pin(@id)", ("id", id));
                await zerar.ExecuteNonQueryAsync(ct);
            }
            return alterou;
        }, ct);
    }
}

public sealed class RepositorioClientes(BancoDados banco) : IRepositorioClientes
{
    public async Task<string> ListarAsync(string? busca, Paginacao p, CancellationToken ct)
    {
        var documento = Application.Validacao.ValidadorDocumento.Normalizar(busca);
        return await banco.JsonAsync("consulta", Sql.Paginado("""
            SELECT c.id, c.nome, c.nome_social, coalesce(c.nome_social, c.nome) AS nome_exibicao,
                   c.tipo_pessoa, c.documento, c.telefone, c.email, c.criado_em,
                   (SELECT count(*) FROM veiculos v WHERE v.cliente_id = c.id) AS qtd_veiculos,
                   count(*) OVER () AS total_geral,
                   row_number() OVER (ORDER BY coalesce(c.nome_social, c.nome), c.id) AS ordem_linha
              FROM clientes c
             WHERE @padrao::text IS NULL
                OR c.nome ILIKE @padrao::text
                OR c.nome_social ILIKE @padrao::text
                OR c.documento = @documento::text
             ORDER BY coalesce(c.nome_social, c.nome), c.id
             LIMIT @limite OFFSET @deslocamento
            """), ct,
            ("padrao", Sql.PadraoContem(busca)), ("documento", documento.Length > 0 ? documento : null),
            ("limite", p.Tamanho), ("deslocamento", p.Deslocamento)) ?? "{}";
    }

    public Task<string?> ObterAsync(long id, CancellationToken ct) =>
        banco.JsonAsync("consulta", Sql.Objeto("""
            SELECT c.*,
                   (SELECT coalesce(json_agg(v ORDER BY v.placa), '[]'::json)
                      FROM (SELECT id, placa, marca, modelo, ano, cor, km FROM veiculos WHERE cliente_id = c.id) v) AS veiculos
              FROM clientes c
             WHERE c.id = @id
            """), ct, ("id", id));

    public Task<long> CriarAsync(ClienteRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.EscalarAsync<long>(Sql.Autor(autor), """
            INSERT INTO clientes (nome, nome_social, tipo_pessoa, documento, telefone, email, endereco, observacoes)
            VALUES (@nome, @nome_social::text, @tipo, @documento, @telefone::text, @email::text, @endereco::text, @observacoes::text)
            RETURNING id
            """, ct, ("nome", r.Nome), ("nome_social", r.NomeSocial), ("tipo", r.TipoPessoa), ("documento", r.Documento),
            ("telefone", r.Telefone), ("email", r.Email), ("endereco", r.Endereco), ("observacoes", r.Observacoes));

    public async Task<bool> AtualizarAsync(long id, ClienteRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        await banco.ExecutarAsync(Sql.Autor(autor), """
            UPDATE clientes
               SET nome = @nome, nome_social = @nome_social::text, tipo_pessoa = @tipo, documento = @documento,
                   telefone = @telefone::text, email = @email::text, endereco = @endereco::text, observacoes = @observacoes::text
             WHERE id = @id
            """, ct, ("nome", r.Nome), ("nome_social", r.NomeSocial), ("tipo", r.TipoPessoa), ("documento", r.Documento),
            ("telefone", r.Telefone), ("email", r.Email), ("endereco", r.Endereco), ("observacoes", r.Observacoes), ("id", id)) > 0;

    public async Task<bool> ExcluirAsync(long id, UsuarioAutenticado autor, CancellationToken ct) =>
        await banco.ExecutarAsync(Sql.Autor(autor), "DELETE FROM clientes WHERE id = @id", ct, ("id", id)) > 0;
}

public sealed class RepositorioVeiculos(BancoDados banco) : IRepositorioVeiculos
{
    public async Task<string> ListarAsync(long? clienteId, string? placa, Paginacao p, CancellationToken ct) =>
        await banco.JsonAsync("consulta", Sql.Paginado("""
            SELECT v.id, v.cliente_id, coalesce(c.nome_social, c.nome) AS cliente_nome, v.placa, v.marca, v.modelo, v.ano, v.cor, v.km,
                   count(*) OVER () AS total_geral,
                   row_number() OVER (ORDER BY v.placa) AS ordem_linha
              FROM veiculos v
              JOIN clientes c ON c.id = v.cliente_id
             WHERE (@cliente_id::bigint IS NULL OR v.cliente_id = @cliente_id::bigint)
               AND (@placa::text IS NULL OR v.placa LIKE @placa::text)
             ORDER BY v.placa
             LIMIT @limite OFFSET @deslocamento
            """), ct,
            ("cliente_id", clienteId),
            ("placa", string.IsNullOrWhiteSpace(placa) ? null : Sql.PadraoContem(Application.Validacao.ValidadorPlaca.Normalizar(placa))),
            ("limite", p.Tamanho), ("deslocamento", p.Deslocamento)) ?? "{}";

    public Task<string?> ObterAsync(long id, CancellationToken ct) =>
        banco.JsonAsync("consulta", Sql.Objeto("""
            SELECT v.*, coalesce(c.nome_social, c.nome) AS cliente_nome,
                   (SELECT coalesce(json_agg(o ORDER BY o.aberta_em DESC), '[]'::json)
                      FROM (SELECT id, status, aberta_em, km_entrada, valor_total, descricao_problema
                              FROM ordens_servico WHERE veiculo_id = v.id
                             ORDER BY aberta_em DESC LIMIT 20) o) AS historico
              FROM veiculos v
              JOIN clientes c ON c.id = v.cliente_id
             WHERE v.id = @id
            """), ct, ("id", id));

    public Task<long> CriarAsync(VeiculoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.EscalarAsync<long>(Sql.Autor(autor), """
            INSERT INTO veiculos (cliente_id, placa, marca, modelo, ano, cor, km)
            VALUES (@cliente_id, @placa, @marca, @modelo, @ano::smallint, @cor::text, @km)
            RETURNING id
            """, ct, ("cliente_id", r.ClienteId), ("placa", r.Placa), ("marca", r.Marca), ("modelo", r.Modelo),
            ("ano", r.Ano), ("cor", r.Cor), ("km", r.Km ?? 0));

    public async Task<bool> AtualizarAsync(long id, VeiculoRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        await banco.ExecutarAsync(Sql.Autor(autor), """
            UPDATE veiculos
               SET cliente_id = @cliente_id, placa = @placa, marca = @marca, modelo = @modelo,
                   ano = @ano::smallint, cor = @cor::text, km = @km
             WHERE id = @id
            """, ct, ("cliente_id", r.ClienteId), ("placa", r.Placa), ("marca", r.Marca), ("modelo", r.Modelo),
            ("ano", r.Ano), ("cor", r.Cor), ("km", r.Km ?? 0), ("id", id)) > 0;

    public async Task<bool> ExcluirAsync(long id, UsuarioAutenticado autor, CancellationToken ct) =>
        await banco.ExecutarAsync(Sql.Autor(autor), "DELETE FROM veiculos WHERE id = @id", ct, ("id", id)) > 0;
}

public sealed class RepositorioPecas(BancoDados banco) : IRepositorioPecas
{
    public async Task<string> ListarAsync(string? busca, bool somenteAtivas, Paginacao p, CancellationToken ct) =>
        await banco.JsonAsync("consulta", Sql.Paginado("""
            SELECT id, codigo, nome, fabricante, unidade, preco_custo, preco_venda, estoque, estoque_minimo, ativo,
                   (estoque <= estoque_minimo) AS estoque_baixo,
                   count(*) OVER () AS total_geral,
                   row_number() OVER (ORDER BY nome, id) AS ordem_linha
              FROM pecas
             WHERE (NOT @somente_ativas OR ativo)
               AND (@padrao::text IS NULL OR nome ILIKE @padrao::text OR codigo = upper(@termo::text))
             ORDER BY nome, id
             LIMIT @limite OFFSET @deslocamento
            """), ct,
            ("somente_ativas", somenteAtivas), ("padrao", Sql.PadraoContem(busca)), ("termo", busca?.Trim()),
            ("limite", p.Tamanho), ("deslocamento", p.Deslocamento)) ?? "{}";

    public Task<string?> ObterAsync(long id, CancellationToken ct) =>
        banco.JsonAsync("consulta", Sql.Objeto("SELECT * FROM pecas WHERE id = @id"), ct, ("id", id));

    public async Task<Peca?> ObterParaEstoqueAsync(long id, CancellationToken ct) =>
        await banco.TransacaoAsync("consulta", async (c, t) =>
        {
            await using var cmd = BancoDados.Comando(c, t,
                "SELECT id, nome, estoque, estoque_minimo, ativo FROM pecas WHERE id = @id", ("id", id));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct)
                ? Peca.Reconstituir(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetBoolean(4))
                : null;
        }, ct);

    public Task<long> CriarAsync(PecaRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.EscalarAsync<long>(Sql.Autor(autor), """
            INSERT INTO pecas (codigo, nome, fabricante, unidade, preco_custo, preco_venda, estoque, estoque_minimo, ativo)
            VALUES (@codigo, @nome, @fabricante::text, @unidade, @custo, @venda, @estoque, @minimo, @ativo)
            RETURNING id
            """, ct, ("codigo", r.Codigo), ("nome", r.Nome), ("fabricante", r.Fabricante), ("unidade", r.Unidade),
            ("custo", r.PrecoCusto ?? 0m), ("venda", r.PrecoVenda), ("estoque", r.Estoque ?? 0),
            ("minimo", r.EstoqueMinimo ?? 0), ("ativo", r.Ativo ?? true));

    public async Task<bool> AtualizarAsync(long id, PecaRequisicao r, UsuarioAutenticado autor, CancellationToken ct) =>
        await banco.ExecutarAsync(Sql.Autor(autor), """
            UPDATE pecas
               SET codigo = @codigo, nome = @nome, fabricante = @fabricante::text, unidade = @unidade,
                   preco_custo = @custo, preco_venda = @venda, estoque_minimo = @minimo, ativo = @ativo
             WHERE id = @id
            """, ct, ("codigo", r.Codigo), ("nome", r.Nome), ("fabricante", r.Fabricante), ("unidade", r.Unidade),
            ("custo", r.PrecoCusto ?? 0m), ("venda", r.PrecoVenda), ("minimo", r.EstoqueMinimo ?? 0),
            ("ativo", r.Ativo ?? true), ("id", id)) > 0;

    public Task EntradaEstoqueAsync(long id, int quantidade, UsuarioAutenticado autor, CancellationToken ct) =>
        banco.ExecutarAsync(Sql.Autor(autor), "CALL sp_entrada_estoque(@id, @quantidade)", ct,
            ("id", id), ("quantidade", quantidade));

    public async Task<string> AlertasAbertosAsync(CancellationToken ct) =>
        await banco.JsonAsync("consulta", Sql.Lista("""
            SELECT a.id, a.peca_id, p.codigo, p.nome, p.estoque, p.estoque_minimo, a.estoque_no_alerta, a.criado_em
              FROM alertas_estoque a
              JOIN pecas p ON p.id = a.peca_id
             WHERE a.resolvido_em IS NULL
            """, "t.criado_em DESC"), ct) ?? "[]";
}
