namespace OficinaDigital.Domain.Estoque;

/// <summary>
/// Peça em estoque. Valida cedo as regras de sp_adicionar_peca_os /
/// sp_entrada_estoque; quem efetivamente baixa o estoque, com a linha travada,
/// é a procedure.
/// </summary>
public sealed class Peca
{
    public const int EntradaMaxima = 100_000;

    private Peca(long id, string nome, int estoque, int estoqueMinimo, bool ativa)
    {
        Id = id;
        Nome = nome;
        Estoque = estoque;
        EstoqueMinimo = estoqueMinimo;
        Ativa = ativa;
    }

    public long Id { get; }
    public string Nome { get; }
    public int Estoque { get; private set; }
    public int EstoqueMinimo { get; }
    public bool Ativa { get; }

    /// <summary>No mínimo ou abaixo (mesma regra que abre alerta no trigger estoque_baixo).</summary>
    public bool EstaAbaixoDoMinimo => Ativa && Estoque <= EstoqueMinimo;

    public static Peca Reconstituir(long id, string nome, int estoque, int estoqueMinimo, bool ativa)
    {
        if (estoque < 0) throw new RegraDeNegocioException("Estoque não pode ser negativo.", "estoque");
        if (estoqueMinimo < 0) throw new RegraDeNegocioException("Estoque mínimo não pode ser negativo.", "estoque_minimo");
        return new Peca(id, nome, estoque, estoqueMinimo, ativa);
    }

    /// <exception cref="RegraDeNegocioException">Quantidade inválida, peça inativa ou estoque insuficiente.</exception>
    public void BaixarEstoque(int quantidade)
    {
        if (quantidade <= 0)
            throw new RegraDeNegocioException("A quantidade deve ser maior que zero", "quantidade");
        if (!Ativa)
            throw new RegraDeNegocioException($"A peça \"{Nome}\" está inativa", "peca_id");
        if (quantidade > Estoque)
            throw new RegraDeNegocioException($"Estoque insuficiente para \"{Nome}\": disponível {Estoque}, solicitado {quantidade}", "quantidade");
        Estoque -= quantidade;
    }

    /// <exception cref="RegraDeNegocioException">Quantidade fora de 1 a 100000.</exception>
    public void DarEntrada(int quantidade)
    {
        if (quantidade is <= 0 or > EntradaMaxima)
            throw new RegraDeNegocioException($"A quantidade de entrada deve estar entre 1 e {EntradaMaxima}", "quantidade");
        Estoque += quantidade;
    }
}
