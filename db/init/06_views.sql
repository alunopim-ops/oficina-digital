-- =============================================================================
-- Oficina Digital — 06: views de relatório
-- As views rodam com os privilégios do dono, por isso oficina_relatorio lê os
-- relatórios sem ter acesso às tabelas.
-- =============================================================================
SET ROLE oficina_dono;

-- Situação financeira de cada OS (total, pago e saldo).
CREATE VIEW vw_os_financeiro AS
SELECT os.id                                AS os_id,
       os.status,
       os.valor_total,
       coalesce(p.pago, 0)::numeric(12,2)   AS valor_pago,
       (os.valor_total - coalesce(p.pago, 0))::numeric(12,2) AS saldo
  FROM ordens_servico os
  LEFT JOIN (SELECT os_id, sum(valor) AS pago FROM pagamentos GROUP BY os_id) p
         ON p.os_id = os.id;

-- Faturamento por dia (base para filtros por período).
CREATE VIEW vw_faturamento_diario AS
SELECT (pago_em AT TIME ZONE 'America/Sao_Paulo')::date             AS dia,
       count(*)                                                      AS qtd_pagamentos,
       count(DISTINCT os_id)                                         AS qtd_os,
       sum(valor)::numeric(14,2)                                     AS total,
       coalesce(sum(valor) FILTER (WHERE forma = 'dinheiro'), 0)::numeric(14,2) AS dinheiro,
       coalesce(sum(valor) FILTER (WHERE forma = 'pix'), 0)::numeric(14,2)      AS pix,
       coalesce(sum(valor) FILTER (WHERE forma = 'debito'), 0)::numeric(14,2)   AS debito,
       coalesce(sum(valor) FILTER (WHERE forma = 'credito'), 0)::numeric(14,2)  AS credito,
       coalesce(sum(valor) FILTER (WHERE forma = 'boleto'), 0)::numeric(14,2)   AS boleto
  FROM pagamentos
 GROUP BY 1;

-- Faturamento por mês com ticket médio por OS.
CREATE VIEW vw_faturamento_mensal AS
SELECT date_trunc('month', pago_em AT TIME ZONE 'America/Sao_Paulo')::date AS mes,
       count(*)                                                AS qtd_pagamentos,
       count(DISTINCT os_id)                                   AS qtd_os,
       sum(valor)::numeric(14,2)                               AS total,
       round(sum(valor) / count(DISTINCT os_id), 2)            AS ticket_medio,
       coalesce(sum(valor) FILTER (WHERE forma = 'dinheiro'), 0)::numeric(14,2) AS dinheiro,
       coalesce(sum(valor) FILTER (WHERE forma = 'pix'), 0)::numeric(14,2)      AS pix,
       coalesce(sum(valor) FILTER (WHERE forma = 'debito'), 0)::numeric(14,2)   AS debito,
       coalesce(sum(valor) FILTER (WHERE forma = 'credito'), 0)::numeric(14,2)  AS credito,
       coalesce(sum(valor) FILTER (WHERE forma = 'boleto'), 0)::numeric(14,2)   AS boleto
  FROM pagamentos
 GROUP BY 1;

-- Peças ativas com estoque no mínimo ou abaixo dele.
CREATE VIEW vw_estoque_critico AS
SELECT id                                         AS peca_id,
       codigo,
       nome,
       unidade,
       estoque,
       estoque_minimo,
       estoque_minimo - estoque                   AS deficit,
       greatest(estoque_minimo * 2 - estoque, 1)  AS sugestao_compra,
       preco_custo,
       (greatest(estoque_minimo * 2 - estoque, 1) * preco_custo)::numeric(14,2) AS custo_reposicao
  FROM pecas
 WHERE ativo
   AND estoque <= estoque_minimo;

-- Quantidade e valor de OS por status (inclui status sem nenhuma OS).
CREATE VIEW vw_os_por_status AS
SELECT s.status,
       s.ordem,
       count(os.id)                               AS quantidade,
       coalesce(sum(os.valor_total), 0)::numeric(14,2) AS valor_total
  FROM (VALUES ('aberta', 1), ('em_andamento', 2), ('aguardando_peca', 3),
               ('concluida', 4), ('entregue', 5), ('cancelada', 6)) AS s (status, ordem)
  LEFT JOIN ordens_servico os ON os.status = s.status
 GROUP BY s.status, s.ordem;
