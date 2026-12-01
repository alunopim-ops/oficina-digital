-- =============================================================================
-- Testes de restrições: CHECK, UNIQUE, chaves estrangeiras e validação de documento
-- =============================================================================
\set ON_ERROR_STOP on
BEGIN;
CREATE TEMP TABLE cen ON COMMIT DROP AS SELECT * FROM teste.novo_cenario();

-- Validação de CPF/CNPJ (função usada no CHECK) ---------------------------------
SELECT teste.ok(fn_documento_valido('F', '52998224725'),      'CPF válido é aceito');
SELECT teste.ok(NOT fn_documento_valido('F', '52998224724'),  'CPF com dígito verificador errado é rejeitado');
SELECT teste.ok(NOT fn_documento_valido('F', '11111111111'),  'CPF com dígitos repetidos é rejeitado');
SELECT teste.ok(NOT fn_documento_valido('F', '5299822472'),   'CPF com 10 dígitos é rejeitado');
SELECT teste.ok(fn_documento_valido('J', '11222333000181'),   'CNPJ numérico válido é aceito');
SELECT teste.ok(fn_documento_valido('J', '12ABC34501DE35'),   'CNPJ alfanumérico válido é aceito');
SELECT teste.ok(NOT fn_documento_valido('J', '12ABC34501DE36'), 'CNPJ alfanumérico com DV errado é rejeitado');
SELECT teste.ok(NOT fn_documento_valido('J', '12abc34501de35'), 'CNPJ com letras minúsculas é rejeitado');
SELECT teste.ok(NOT fn_documento_valido('F', '11222333000181'), 'CNPJ não passa como CPF');

-- Clientes ---------------------------------------------------------------------
SELECT teste.erro($$INSERT INTO clientes (nome, tipo_pessoa, documento) VALUES ('Fulano de Tal', 'F', '12345678900')$$,
                  '23514', 'CHECK rejeita cliente com CPF inválido');
SELECT teste.erro($$INSERT INTO clientes (nome, tipo_pessoa, documento) VALUES ('Fulano de Tal', 'F', '52998224725')$$,
                  '23505', 'UNIQUE rejeita documento duplicado');
SELECT teste.erro($$INSERT INTO clientes (nome, tipo_pessoa, documento) VALUES ('Al', 'F', '98765432100')$$,
                  '23514', 'CHECK rejeita nome com menos de 3 caracteres');
SELECT teste.erro($$INSERT INTO clientes (nome, tipo_pessoa, documento) VALUES ('Fulano de Tal', 'X', '98765432100')$$,
                  '23514', 'CHECK rejeita tipo de pessoa inválido');
SELECT teste.erro($$INSERT INTO clientes (nome, tipo_pessoa, documento, telefone) VALUES ('Fulano de Tal', 'F', '98765432100', '0011223344')$$,
                  '23514', 'CHECK rejeita telefone com DDD iniciado em zero');
SELECT teste.erro($$INSERT INTO clientes (nome, tipo_pessoa, documento, email) VALUES ('Fulano de Tal', 'F', '98765432100', 'Fulano@Exemplo.com')$$,
                  '23514', 'CHECK exige e-mail em minúsculas');
SELECT teste.erro($$INSERT INTO clientes (nome, tipo_pessoa, documento) VALUES (NULL, 'F', '98765432100')$$,
                  '23502', 'NOT NULL rejeita cliente sem nome');

-- Veículos ---------------------------------------------------------------------
SELECT teste.erro(format($$INSERT INTO veiculos (cliente_id, placa, marca, modelo) VALUES (%s, 'abc1234', 'Fiat', 'Uno')$$, cliente_id),
                  '23514', 'CHECK rejeita placa em minúsculas') FROM cen;
SELECT teste.erro(format($$INSERT INTO veiculos (cliente_id, placa, marca, modelo) VALUES (%s, 'AB12345', 'Fiat', 'Uno')$$, cliente_id),
                  '23514', 'CHECK rejeita placa fora do padrão') FROM cen;
SELECT teste.erro(format($$INSERT INTO veiculos (cliente_id, placa, marca, modelo, km) VALUES (%s, 'QWE1R23', 'Fiat', 'Uno', -1)$$, cliente_id),
                  '23514', 'CHECK rejeita km negativo') FROM cen;
SELECT teste.erro(format($$INSERT INTO veiculos (cliente_id, placa, marca, modelo, ano) VALUES (%s, 'QWE1R23', 'Fiat', 'Uno', 1900)$$, cliente_id),
                  '23514', 'CHECK rejeita ano anterior a 1950') FROM cen;
SELECT teste.erro($$INSERT INTO veiculos (cliente_id, placa, marca, modelo) VALUES (999999999, 'QWE1R23', 'Fiat', 'Uno')$$,
                  '23503', 'FK rejeita veículo de cliente inexistente');
SELECT teste.erro(format($$INSERT INTO veiculos (cliente_id, placa, marca, modelo) VALUES (%s, 'BRA2E19', 'Fiat', 'Uno')$$, cliente_id),
                  '23505', 'UNIQUE rejeita placa duplicada') FROM cen;
DO $$
DECLARE c record;
BEGIN
    SELECT * INTO c FROM cen;
    INSERT INTO veiculos (cliente_id, placa, marca, modelo) VALUES (c.cliente_id, 'QWE1R23', 'Fiat', 'Uno');
    INSERT INTO veiculos (cliente_id, placa, marca, modelo) VALUES (c.cliente_id, 'QWE1234', 'Fiat', 'Uno');
    PERFORM teste.ok(true, 'placas Mercosul (QWE1R23) e antiga (QWE1234) são aceitas');
END $$;
SELECT teste.erro(format('DELETE FROM clientes WHERE id = %s', cliente_id),
                  '23503', 'FK impede excluir cliente com veículos') FROM cen;

-- Peças ------------------------------------------------------------------------
SELECT teste.erro($$INSERT INTO pecas (codigo, nome, preco_custo, preco_venda) VALUES ('X-1', 'Peça', 50, 40)$$,
                  '23514', 'CHECK rejeita preço de venda menor que o custo');
SELECT teste.erro($$INSERT INTO pecas (codigo, nome, preco_venda, estoque) VALUES ('X-1', 'Peça', 40, -1)$$,
                  '23514', 'CHECK rejeita estoque negativo');
SELECT teste.erro($$INSERT INTO pecas (codigo, nome, preco_venda, unidade) VALUES ('X-1', 'Peça', 40, 'XX')$$,
                  '23514', 'CHECK rejeita unidade inválida');
SELECT teste.erro($$INSERT INTO pecas (codigo, nome, preco_venda) VALUES ('x-minusculo', 'Peça', 40)$$,
                  '23514', 'CHECK rejeita código em minúsculas');
SELECT teste.erro($$INSERT INTO pecas (codigo, nome, preco_venda) VALUES ('OLEO-5W30', 'Outra', 40)$$,
                  '23505', 'UNIQUE rejeita código de peça duplicado');
SELECT teste.erro($$DELETE FROM pecas WHERE codigo = 'OLEO-5W30'$$,
                  '23503', 'FK impede excluir peça usada em OS');

-- Usuários ---------------------------------------------------------------------
SELECT teste.erro($$INSERT INTO usuarios (nome, email, senha_hash, perfil) VALUES ('Usuário', 'u@teste.local', 'senha-em-texto', 'admin')$$,
                  '23514', 'CHECK rejeita senha que não está no formato PBKDF2');
SELECT teste.erro($$INSERT INTO usuarios (nome, email, senha_hash, perfil) VALUES ('Usuário', 'u@teste.local', 'PBKDF2-SHA256$210000$AA==$AA==', 'gerente')$$,
                  '23514', 'CHECK rejeita perfil inexistente');
SELECT teste.erro($$INSERT INTO usuarios (nome, email, senha_hash, perfil) VALUES ('Usuário', 'admin@oficina.local', 'PBKDF2-SHA256$210000$AA==$AA==', 'admin')$$,
                  '23505', 'UNIQUE rejeita e-mail de usuário duplicado');

-- Ordens de serviço ------------------------------------------------------------
SELECT teste.erro(format($$INSERT INTO ordens_servico (cliente_id, veiculo_id, km_entrada, descricao_problema)
                           SELECT %s, id, 999999, 'Teste' FROM veiculos WHERE placa = 'BRA2E19'$$, cliente_id),
                  'P0001', 'OS rejeita veículo que pertence a outro cliente') FROM cen;
SELECT teste.erro(format($$INSERT INTO ordens_servico (cliente_id, veiculo_id, km_entrada, descricao_problema)
                           VALUES (%s, 999999999, 1000, 'Teste')$$, cliente_id),
                  'P0002', 'OS rejeita veículo inexistente') FROM cen;
SELECT teste.erro(format($$INSERT INTO ordens_servico (cliente_id, veiculo_id, mecanico_id, km_entrada, descricao_problema)
                           VALUES (%s, %s, %s, 1000, 'Teste')$$, cliente_id, veiculo_id, atendente_id),
                  'P0001', 'OS rejeita responsável que não é mecânico') FROM cen;
SELECT teste.erro(format($$INSERT INTO ordens_servico (cliente_id, veiculo_id, km_entrada, descricao_problema)
                           VALUES (%s, %s, 1000, 'X')$$, cliente_id, veiculo_id),
                  '23514', 'CHECK rejeita descrição do problema curta') FROM cen;
SELECT teste.erro(format('UPDATE ordens_servico SET desconto = 10 WHERE id = %s', os_id),
                  '23514', 'CHECK rejeita desconto maior que o total') FROM cen;
SELECT teste.erro(format($$UPDATE ordens_servico SET status = 'perdida' WHERE id = %s$$, os_id),
                  '23514', 'CHECK rejeita status inexistente') FROM cen;
SELECT teste.erro(format($$UPDATE ordens_servico SET status = 'entregue' WHERE id = %s$$, os_id),
                  '23514', 'CHECK exige data de entrega para status entregue') FROM cen;
SELECT teste.igual((SELECT status FROM ordens_servico WHERE id = c.os_id)::text, 'aberta', 'OS nasce com status aberta') FROM cen c;

-- Itens e pagamentos -----------------------------------------------------------
SELECT teste.erro(format($$INSERT INTO itens_servico_os (os_id, descricao, quantidade, valor_unitario) VALUES (%s, 'Mão de obra', 0, 10)$$, os_id),
                  '23514', 'CHECK rejeita item de serviço com quantidade zero') FROM cen;
SELECT teste.erro(format($$INSERT INTO itens_servico_os (os_id, descricao, valor_unitario) VALUES (%s, 'Mão de obra', -5)$$, os_id),
                  '23514', 'CHECK rejeita item de serviço com valor negativo') FROM cen;
SELECT teste.erro(format($$INSERT INTO pagamentos (os_id, valor, forma) VALUES (%s, 0, 'pix')$$, os_id),
                  '23514', 'CHECK rejeita pagamento com valor zero') FROM cen;
SELECT teste.erro(format($$INSERT INTO pagamentos (os_id, valor, forma) VALUES (%s, 0, 'cheque')$$, os_id),
                  '23514', 'CHECK rejeita forma de pagamento inválida') FROM cen;

-- Alertas: no máximo um em aberto por peça --------------------------------------
SELECT teste.erro($$INSERT INTO alertas_estoque (peca_id, estoque_no_alerta, estoque_minimo)
                    SELECT id, 0, 0 FROM pecas WHERE codigo = 'VELA-IGN-04'$$,
                  '23505', 'índice único parcial impede dois alertas abertos para a mesma peça');

ROLLBACK;
