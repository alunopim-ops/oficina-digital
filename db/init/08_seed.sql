-- =============================================================================
-- Oficina Digital — 08: dados de demonstração
-- ATENÇÃO: os três usuários abaixo usam a senha "senhaforte123".
-- Troque as senhas antes de qualquer uso real (ver README).
-- Hash: PBKDF2-SHA256, 210.000 iterações, salt de 16 bytes, chave de 32 bytes.
-- =============================================================================
SET ROLE oficina_dono;
SELECT set_config('app.usuario', 'seed', false);

INSERT INTO usuarios (nome, email, senha_hash, perfil) VALUES
    ('Administrador',       'admin@oficina.local',
     'PBKDF2-SHA256$210000$knZ1tbbGr+6yhZUiFw4iyQ==$ZpQumQ0wrIhS9UpNE43iw+8gQBkCJHjqIcm7b5ODem4=', 'admin'),
    ('Atendente Recepção',  'atendente@oficina.local',
     'PBKDF2-SHA256$210000$o8M6V2QicX2OIjoe9NlnRQ==$FezNU4YEtLxWmgH4ezGXSQBPVIDL4zxd8/cXJ7CpLGk=', 'atendente'),
    ('Mecânico Demonstração', 'mecanico@oficina.local',
     'PBKDF2-SHA256$210000$VOji4HLdeGNJ+G+a/fNlPw==$VpzzUkOlRptiWLhoK9FvX0u5cIWEsHSK74LVpEzBKY8=', 'mecanico');

INSERT INTO clientes (nome, tipo_pessoa, documento, telefone, email, endereco) VALUES
    ('Maria Aparecida da Silva', 'F', '52998224725', '11987654321', 'maria.silva@exemplo.com.br', 'Rua das Flores, 120 - São Paulo/SP'),
    ('João Pedro Oliveira',      'F', '11144477735', '1133224455',  NULL,                          'Av. Brasil, 900 - Campinas/SP'),
    ('Transportes Rota Sul Ltda', 'J', '11222333000181', '1140028922', 'frota@rotasul.exemplo.com', 'Rod. Anhanguera, km 20 - Osasco/SP'),
    ('Comercial Nova Era (CNPJ alfanumérico)', 'J', '12ABC34501DE35', '11955554444', NULL, NULL);

INSERT INTO veiculos (cliente_id, placa, marca, modelo, ano, cor, km)
SELECT c.id, v.placa, v.marca, v.modelo, v.ano, v.cor, v.km
  FROM (VALUES
        ('52998224725',    'BRA2E19', 'Volkswagen', 'Gol 1.0',       2019, 'Prata',  58200),
        ('11144477735',    'ABC1234', 'Fiat',       'Uno Mille',     2010, 'Branco', 143900),
        ('11222333000181', 'RTS4F56', 'Mercedes',   'Accelo 1016',   2021, 'Branco', 210450),
        ('11222333000181', 'RTS7G89', 'Renault',    'Master Furgão', 2022, 'Branco', 98300)
       ) AS v (documento, placa, marca, modelo, ano, cor, km)
  JOIN clientes c ON c.documento = v.documento;

INSERT INTO pecas (codigo, nome, fabricante, unidade, preco_custo, preco_venda, estoque, estoque_minimo) VALUES
    ('OLEO-5W30',   'Óleo motor 5W30 sintético 1L', 'Lubrax',  'L',  32.00,  54.90, 40, 12),
    ('FILT-OLEO-01','Filtro de óleo',                'Tecfil',  'UN', 18.50,  35.00, 15,  5),
    ('PAST-FREIO-D','Pastilha de freio dianteira',   'Cobreq',  'JG', 85.00, 159.90,  6,  4),
    ('VELA-IGN-04', 'Vela de ignição',               'NGK',     'UN', 21.00,  39.90,  3,  8),
    ('CORR-DENT-01','Correia dentada',               'Gates',   'UN', 95.00, 189.00,  2,  2),
    ('FLUIDO-DOT4', 'Fluido de freio DOT4 500ml',    'Bosch',   'UN', 19.90,  36.50, 10,  3);

-- Uma OS de exemplo, já com serviço, peças e pagamento parcial.
DO $$
DECLARE
    v_os        bigint;
    v_pag       bigint;
    v_oleo      bigint;
    v_filtro    bigint;
    v_pastilha  bigint;
    v_atendente bigint;
BEGIN
    -- CALL não aceita subconsulta como argumento: os ids vão para variáveis.
    SELECT id INTO v_oleo     FROM pecas    WHERE codigo = 'OLEO-5W30';
    SELECT id INTO v_filtro   FROM pecas    WHERE codigo = 'FILT-OLEO-01';
    SELECT id INTO v_pastilha FROM pecas    WHERE codigo = 'PAST-FREIO-D';
    SELECT id INTO v_atendente FROM usuarios WHERE email = 'atendente@oficina.local';

    INSERT INTO ordens_servico (cliente_id, veiculo_id, mecanico_id, km_entrada, descricao_problema)
    SELECT c.id, v.id, u.id, 58350, 'Revisão dos 60 mil km e ruído ao frear'
      FROM clientes c
      JOIN veiculos v ON v.cliente_id = c.id AND v.placa = 'BRA2E19'
      JOIN usuarios u ON u.email = 'mecanico@oficina.local'
     WHERE c.documento = '52998224725'
    RETURNING id INTO v_os;

    CALL sp_atualizar_status_os(v_os, 'em_andamento');

    INSERT INTO itens_servico_os (os_id, descricao, quantidade, valor_unitario)
    VALUES (v_os, 'Troca de óleo e filtro', 1, 80.00),
           (v_os, 'Substituição de pastilhas dianteiras', 1, 120.00);

    CALL sp_adicionar_peca_os(v_os, v_oleo, 4);
    CALL sp_adicionar_peca_os(v_os, v_filtro, 1);
    CALL sp_adicionar_peca_os(v_os, v_pastilha, 1);

    CALL sp_registrar_pagamento(v_os, 200.00, 'pix', v_atendente, 1, 'Sinal', v_pag);

    -- Segunda OS, aberta e sem mecânico, para o fluxo de atribuição.
    INSERT INTO ordens_servico (cliente_id, veiculo_id, km_entrada, descricao_problema)
    SELECT c.id, v.id, 144100, 'Motor falhando em marcha lenta'
      FROM clientes c
      JOIN veiculos v ON v.cliente_id = c.id AND v.placa = 'ABC1234'
     WHERE c.documento = '11144477735';
END
$$;

SELECT set_config('app.usuario', '', false);
