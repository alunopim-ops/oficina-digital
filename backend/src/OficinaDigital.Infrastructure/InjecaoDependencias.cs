using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OficinaDigital.Application.Portas;
using OficinaDigital.Application.Servicos;
using OficinaDigital.Infrastructure.Banco;
using OficinaDigital.Infrastructure.Repositorios;
using OficinaDigital.Infrastructure.Seguranca;

namespace OficinaDigital.Infrastructure;

public static class InjecaoDependencias
{
    public static IServiceCollection AdicionarInfraestrutura(this IServiceCollection servicos, string stringConexao)
    {
        if (string.IsNullOrWhiteSpace(stringConexao))
            throw new InvalidOperationException("String de conexão 'ConnectionStrings:Oficina' não configurada.");

        var construtor = new NpgsqlDataSourceBuilder(stringConexao);
        construtor.ConnectionStringBuilder.ApplicationName ??= "oficina-digital-api";
        var fonte = construtor.Build();

        servicos.AddSingleton(fonte);
        servicos.AddSingleton<BancoDados>();
        servicos.AddSingleton<IHashSenha, HashSenhaPbkdf2>();
        servicos.AddSingleton<IRepositorioUsuarios, RepositorioUsuarios>();
        servicos.AddSingleton<IRepositorioClientes, RepositorioClientes>();
        servicos.AddSingleton<IRepositorioVeiculos, RepositorioVeiculos>();
        servicos.AddSingleton<IRepositorioPecas, RepositorioPecas>();
        servicos.AddSingleton<IRepositorioOrdens, RepositorioOrdens>();
        servicos.AddSingleton<IRepositorioPagamentos, RepositorioPagamentos>();
        servicos.AddSingleton<IRepositorioRelatorios, RepositorioRelatorios>();
        servicos.AddSingleton<IRepositorioSincronizacao, RepositorioSincronizacao>();
        servicos.AddSingleton<IRepositorioPonto, RepositorioPonto>();
        servicos.AddSingleton<ServicoSincronizacao>();
        servicos.AddSingleton<ServicoOrdemServico>();
        return servicos;
    }
}
