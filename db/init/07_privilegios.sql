-- =============================================================================
-- Oficina Digital — 07: privilégios mínimos
--
-- oficina_app (API)
--   * lê o necessário; escreve só nas colunas editáveis pelo usuário;
--   * NÃO altera status/valores da OS, estoque, itens de peça nem pagamentos
--     diretamente: isso passa pelas procedures (SECURITY DEFINER);
--   * NÃO lê senha_hash (usa fn_credenciais_usuario);
--   * auditoria e alertas: somente leitura (gravados por trigger).
-- oficina_relatorio (BI / consultas)
--   * somente SELECT nas views vw_*.
-- =============================================================================
SET ROLE oficina_dono;

-- Usuários ---------------------------------------------------------------------
GRANT SELECT (id, nome, email, perfil, ativo, criado_em, atualizado_em) ON usuarios TO oficina_app;
GRANT INSERT (nome, email, senha_hash, perfil, ativo)                   ON usuarios TO oficina_app;
GRANT UPDATE (nome, email, senha_hash, perfil, ativo)                   ON usuarios TO oficina_app;

-- Clientes ---------------------------------------------------------------------
GRANT SELECT, DELETE ON clientes TO oficina_app;
GRANT INSERT (nome, tipo_pessoa, documento, telefone, email, endereco, observacoes) ON clientes TO oficina_app;
GRANT UPDATE (nome, tipo_pessoa, documento, telefone, email, endereco, observacoes) ON clientes TO oficina_app;

-- Veículos ---------------------------------------------------------------------
GRANT SELECT, DELETE ON veiculos TO oficina_app;
GRANT INSERT (cliente_id, placa, marca, modelo, ano, cor, km) ON veiculos TO oficina_app;
GRANT UPDATE (cliente_id, placa, marca, modelo, ano, cor, km) ON veiculos TO oficina_app;

-- Peças (estoque só por procedure) ----------------------------------------------
GRANT SELECT ON pecas TO oficina_app;
GRANT INSERT (codigo, nome, fabricante, unidade, preco_custo, preco_venda, estoque, estoque_minimo, ativo) ON pecas TO oficina_app;
GRANT UPDATE (codigo, nome, fabricante, unidade, preco_custo, preco_venda, estoque_minimo, ativo)          ON pecas TO oficina_app;

-- Ordens de serviço (status e valores só por procedure/trigger) -----------------
GRANT SELECT ON ordens_servico TO oficina_app;
GRANT INSERT (cliente_id, veiculo_id, mecanico_id, km_entrada, descricao_problema, previsao_entrega) ON ordens_servico TO oficina_app;
GRANT UPDATE (mecanico_id, descricao_problema, diagnostico, desconto, previsao_entrega)              ON ordens_servico TO oficina_app;

-- Itens de serviço --------------------------------------------------------------
GRANT SELECT, DELETE ON itens_servico_os TO oficina_app;
GRANT INSERT (os_id, descricao, quantidade, valor_unitario) ON itens_servico_os TO oficina_app;
GRANT UPDATE (descricao, quantidade, valor_unitario)        ON itens_servico_os TO oficina_app;

-- Somente leitura para a API ----------------------------------------------------
GRANT SELECT ON itens_peca_os, pagamentos, alertas_estoque, auditoria TO oficina_app;

-- Idempotência do /api/sync -----------------------------------------------------
GRANT SELECT, INSERT ON sincronizacoes TO oficina_app;

-- Views ------------------------------------------------------------------------
GRANT SELECT ON vw_os_financeiro, vw_faturamento_diario, vw_faturamento_mensal,
                vw_estoque_critico, vw_os_por_status
   TO oficina_app, oficina_relatorio;

-- Rotinas ----------------------------------------------------------------------
GRANT EXECUTE ON FUNCTION fn_documento_valido(char, text) TO oficina_app;
GRANT EXECUTE ON FUNCTION fn_credenciais_usuario(text)    TO oficina_app;
GRANT EXECUTE ON PROCEDURE sp_adicionar_peca_os(bigint, bigint, integer)  TO oficina_app;
GRANT EXECUTE ON PROCEDURE sp_remover_peca_os(bigint, bigint, integer)    TO oficina_app;
GRANT EXECUTE ON PROCEDURE sp_entrada_estoque(bigint, integer)            TO oficina_app;
GRANT EXECUTE ON PROCEDURE sp_registrar_pagamento(bigint, numeric, text, bigint, integer, text, bigint) TO oficina_app;
GRANT EXECUTE ON PROCEDURE sp_atualizar_status_os(bigint, text)           TO oficina_app;
