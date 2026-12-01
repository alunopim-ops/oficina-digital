using OficinaDigital.Domain.ValueObjects;

namespace OficinaDigital.Application.Validacao;

/// <summary>
/// Fachada de validação de CPF/CNPJ. A regra mora no value object
/// <see cref="Documento"/> (Domain); esta classe só repassa, para manter a API
/// usada pelos validadores de requisição.
/// </summary>
public static class ValidadorDocumento
{
    public static string Normalizar(string? documento) => Documento.Normalizar(documento);

    public static bool CpfValido(string? cpf) => Documento.CpfValido(cpf);

    public static bool CnpjValido(string? cnpj) => Documento.CnpjValido(cnpj);

    /// <summary>Valida conforme o tipo de pessoa: 'F' (CPF) ou 'J' (CNPJ).</summary>
    public static bool Valido(string? tipoPessoa, string? documento) => Documento.TentarCriar(tipoPessoa, documento, out _);
}
