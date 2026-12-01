namespace OficinaDigital.Application.Erros;

/// <summary>Registro inexistente (ou fora do alcance do usuário). A API responde 404.</summary>
public sealed class RecursoNaoEncontradoException(string mensagem) : Exception(mensagem);
