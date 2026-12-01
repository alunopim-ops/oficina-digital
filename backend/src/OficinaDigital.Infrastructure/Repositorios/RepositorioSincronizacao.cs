using Npgsql;
using OficinaDigital.Application.Contratos;
using OficinaDigital.Application.Erros;
using OficinaDigital.Application.Portas;
using OficinaDigital.Domain;
using OficinaDigital.Infrastructure.Banco;

namespace OficinaDigital.Infrastructure.Repositorios;

/// <summary>
/// Aplica operações do modo offline. A operação e o registro em sincronizacoes
/// ficam na mesma transação: ou as duas coisas acontecem, ou nenhuma. Um reenvio
/// com o mesmo id devolve o resultado gravado, sem reaplicar.
/// </summary>
public sealed class RepositorioSincronizacao(BancoDados banco) : IRepositorioSincronizacao
{
    private sealed class OperacaoRejeitada(string mensagem) : Exception(mensagem);

    public async Task<ResultadoOperacaoSync> AplicarAsync(OperacaoSync op, UsuarioAutenticado u, CancellationToken ct)
    {
        var id = op.Id!.Value;
        try
        {
            var anterior = await BuscarAnteriorAsync(id, u, ct);
            if (anterior is not null) return anterior;

            await banco.TransacaoAsync(Sql.Autor(u) + " [sync]", async (c, t) =>
            {
                await AplicarNaTransacaoAsync(c, t, op, u, ct);
                await RegistrarAsync(c, t, op, u, true, null, ct);
                return true;
            }, ct);
            return new(id, true, true, false, null);
        }
        catch (OperacaoRejeitada e)
        {
            return await RegistrarFalhaAsync(op, u, e.Message, ct);
        }
        catch (PostgresException e) when (e.SqlState == "23505" && e.ConstraintName == "pk_sincronizacoes")
        {
            // Outro envio simultâneo gravou a mesma operação primeiro.
            return await BuscarAnteriorAsync(id, u, ct) ?? new(id, false, false, false, "Tente novamente.");
        }
        catch (PostgresException e) when (TradutorErroBanco.Definitivo(e.SqlState))
        {
            var traduzido = TradutorErroBanco.Traduzir(e.SqlState, e.MessageText, e.ConstraintName);
            return await RegistrarFalhaAsync(op, u, traduzido.Detalhe, ct);
        }
        catch (Exception e) when (e is NpgsqlException or TimeoutException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return new(id, false, false, false, "Falha temporária ao acessar o banco. A operação será reenviada.");
        }
    }

    private async Task<ResultadoOperacaoSync?> BuscarAnteriorAsync(Guid id, UsuarioAutenticado u, CancellationToken ct) =>
        await banco.TransacaoAsync("consulta", async (c, t) =>
        {
            await using var cmd = BancoDados.Comando(c, t,
                "SELECT usuario_id, sucesso, mensagem FROM sincronizacoes WHERE id = @id", ("id", id));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            if (r.GetInt64(0) != u.Id)
                return new ResultadoOperacaoSync(id, false, true, false, "Identificador de operação já utilizado por outro usuário.");
            return new ResultadoOperacaoSync(id, r.GetBoolean(1), true, true, r.IsDBNull(2) ? null : r.GetString(2));
        }, ct);

    private static async Task AplicarNaTransacaoAsync(NpgsqlConnection c, NpgsqlTransaction t, OperacaoSync op,
        UsuarioAutenticado u, CancellationToken ct)
    {
        // Mecânico só altera as próprias OS; para os demais perfis basta a OS existir.
        await using (var acesso = BancoDados.Comando(c, t, """
            SELECT EXISTS (SELECT 1 FROM ordens_servico
                            WHERE id = @os AND (@mecanico::bigint IS NULL OR mecanico_id = @mecanico::bigint))
            """, ("os", op.OsId), ("mecanico", u.EhMecanico ? u.Id : null)))
        {
            if (!(bool)(await acesso.ExecuteScalarAsync(ct))!)
                throw new OperacaoRejeitada($"Ordem de serviço {op.OsId} não encontrada.");
        }

        switch (op.Tipo)
        {
            case TiposOperacaoSync.Status:
                await using (var cmd = BancoDados.Comando(c, t, "CALL sp_atualizar_status_os(@os, @status)",
                                 ("os", op.OsId), ("status", op.Status)))
                    await cmd.ExecuteNonQueryAsync(ct);
                break;

            case TiposOperacaoSync.Diagnostico:
                await using (var cmd = BancoDados.Comando(c, t, """
                    UPDATE ordens_servico SET diagnostico = @diagnostico
                     WHERE id = @os AND status NOT IN ('entregue', 'cancelada')
                    """, ("os", op.OsId), ("diagnostico", op.Diagnostico!.Trim())))
                {
                    if (await cmd.ExecuteNonQueryAsync(ct) == 0)
                        throw new OperacaoRejeitada("A OS já foi encerrada e não aceita alteração de diagnóstico.");
                }
                break;

            case TiposOperacaoSync.Peca:
                await using (var cmd = BancoDados.Comando(c, t, "CALL sp_adicionar_peca_os(@os, @peca, @quantidade)",
                                 ("os", op.OsId), ("peca", op.PecaId), ("quantidade", op.Quantidade)))
                    await cmd.ExecuteNonQueryAsync(ct);
                break;
        }
    }

    private static async Task RegistrarAsync(NpgsqlConnection c, NpgsqlTransaction t, OperacaoSync op,
        UsuarioAutenticado u, bool sucesso, string? mensagem, CancellationToken ct)
    {
        await using var cmd = BancoDados.Comando(c, t, """
            INSERT INTO sincronizacoes (id, usuario_id, tipo, os_id, sucesso, mensagem, criado_no_dispositivo)
            VALUES (@id, @usuario, @tipo, @os, @sucesso, @mensagem::text, @criado::timestamptz)
            """, ("id", op.Id), ("usuario", u.Id), ("tipo", op.Tipo), ("os", op.OsId), ("sucesso", sucesso),
            ("mensagem", mensagem is { Length: > 300 } ? mensagem[..300] : mensagem),
            // Npgsql exige offset zero para timestamptz.
            ("criado", op.CriadoEm?.ToUniversalTime()));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Grava a rejeição (em transação própria) para que reenvios recebam a mesma resposta.</summary>
    private async Task<ResultadoOperacaoSync> RegistrarFalhaAsync(OperacaoSync op, UsuarioAutenticado u, string mensagem, CancellationToken ct)
    {
        try
        {
            await banco.TransacaoAsync(Sql.Autor(u) + " [sync]", async (c, t) =>
            {
                await RegistrarAsync(c, t, op, u, false, mensagem, ct);
                return true;
            }, ct);
        }
        catch (PostgresException e) when (e.SqlState == "23505")
        {
            return await BuscarAnteriorAsync(op.Id!.Value, u, ct) ?? new(op.Id, false, true, false, mensagem);
        }
        return new(op.Id, false, true, false, mensagem);
    }
}
