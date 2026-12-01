namespace OficinaDigital.Application.Validacao;

/// <summary>Acumula erros de validação por campo (chaves em snake_case, como no JSON).</summary>
public sealed class ErrosValidacao
{
    private readonly Dictionary<string, List<string>> _erros = new(StringComparer.Ordinal);

    public bool Vazio => _erros.Count == 0;

    public void Adicionar(string campo, string mensagem)
    {
        if (!_erros.TryGetValue(campo, out var lista))
            _erros[campo] = lista = [];
        lista.Add(mensagem);
    }

    /// <summary>Registra o erro quando <paramref name="invalido"/> for verdadeiro.</summary>
    public void Se(bool invalido, string campo, string mensagem)
    {
        if (invalido) Adicionar(campo, mensagem);
    }

    public IReadOnlyDictionary<string, string[]> ParaDicionario() =>
        _erros.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
}

/// <summary>Resultado de uma validação: o valor normalizado ou os erros por campo.</summary>
public sealed class Resultado<T>
{
    private Resultado(T? valor, IReadOnlyDictionary<string, string[]> erros)
    {
        Valor = valor;
        Erros = erros;
    }

    public T? Valor { get; }
    public IReadOnlyDictionary<string, string[]> Erros { get; }
    public bool Ok => Erros.Count == 0;

    public static Resultado<T> De(T valor, ErrosValidacao erros) =>
        erros.Vazio ? new(valor, new Dictionary<string, string[]>()) : new(default, erros.ParaDicionario());

    public static Resultado<T> Falha(string campo, string mensagem)
    {
        var e = new ErrosValidacao();
        e.Adicionar(campo, mensagem);
        return new(default, e.ParaDicionario());
    }
}
