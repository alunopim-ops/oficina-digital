-- =============================================================================
-- Oficina Digital — 03: tabelas, restrições e índices
-- Convenção de nomes de restrição: pk_, fk_, uq_, ck_ (a API traduz pelo nome).
-- =============================================================================
SET ROLE oficina_dono;

-- -----------------------------------------------------------------------------
-- Usuários do sistema (login da API)
-- -----------------------------------------------------------------------------
CREATE TABLE usuarios (
    id            bigint GENERATED ALWAYS AS IDENTITY,
    nome          varchar(120) NOT NULL,
    email         varchar(160) NOT NULL,
    senha_hash    text         NOT NULL,
    perfil        varchar(12)  NOT NULL,
    ativo         boolean      NOT NULL DEFAULT true,
    criado_em     timestamptz  NOT NULL DEFAULT now(),
    atualizado_em timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT pk_usuarios PRIMARY KEY (id),
    CONSTRAINT uq_usuarios_email UNIQUE (email),
    CONSTRAINT ck_usuarios_nome CHECK (length(btrim(nome)) >= 3),
    CONSTRAINT ck_usuarios_email CHECK (email = lower(email) AND email ~ '^[^@\s]+@[^@\s]+\.[^@\s]+$'),
    CONSTRAINT ck_usuarios_senha_hash CHECK (senha_hash ~ '^PBKDF2-SHA256\$[0-9]+\$[A-Za-z0-9+/=]+\$[A-Za-z0-9+/=]+$'),
    CONSTRAINT ck_usuarios_perfil CHECK (perfil IN ('admin', 'atendente', 'mecanico'))
);

-- -----------------------------------------------------------------------------
-- Clientes (pessoa física ou jurídica)
-- -----------------------------------------------------------------------------
CREATE TABLE clientes (
    id            bigint GENERATED ALWAYS AS IDENTITY,
    nome          varchar(150) NOT NULL,
    tipo_pessoa   char(1)      NOT NULL,
    documento     varchar(14)  NOT NULL,
    telefone      varchar(11),
    email         varchar(160),
    endereco      varchar(250),
    observacoes   text,
    criado_em     timestamptz  NOT NULL DEFAULT now(),
    atualizado_em timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT pk_clientes PRIMARY KEY (id),
    CONSTRAINT uq_clientes_documento UNIQUE (documento),
    CONSTRAINT ck_clientes_nome CHECK (length(btrim(nome)) >= 3),
    CONSTRAINT ck_clientes_tipo_pessoa CHECK (tipo_pessoa IN ('F', 'J')),
    CONSTRAINT ck_clientes_documento CHECK (fn_documento_valido(tipo_pessoa, documento)),
    CONSTRAINT ck_clientes_telefone CHECK (telefone ~ '^[1-9][0-9][0-9]{8,9}$'),
    CONSTRAINT ck_clientes_email CHECK (email = lower(email) AND email ~ '^[^@\s]+@[^@\s]+\.[^@\s]+$')
);
-- Busca por nome com ILIKE '%termo%' usando trigramas.
CREATE INDEX ix_clientes_nome_trgm ON clientes USING gin (nome gin_trgm_ops);

-- -----------------------------------------------------------------------------
-- Veículos
-- -----------------------------------------------------------------------------
CREATE TABLE veiculos (
    id            bigint GENERATED ALWAYS AS IDENTITY,
    cliente_id    bigint       NOT NULL,
    placa         varchar(7)   NOT NULL,
    marca         varchar(60)  NOT NULL,
    modelo        varchar(80)  NOT NULL,
    ano           smallint,
    cor           varchar(30),
    km            integer      NOT NULL DEFAULT 0,
    criado_em     timestamptz  NOT NULL DEFAULT now(),
    atualizado_em timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT pk_veiculos PRIMARY KEY (id),
    CONSTRAINT fk_veiculos_cliente FOREIGN KEY (cliente_id) REFERENCES clientes (id) ON DELETE RESTRICT,
    CONSTRAINT uq_veiculos_placa UNIQUE (placa),
    -- Placa antiga (ABC1234) ou Mercosul (ABC1D23), sem hífen e em maiúsculas.
    CONSTRAINT ck_veiculos_placa CHECK (placa ~ '^[A-Z]{3}[0-9][A-Z0-9][0-9]{2}$'),
    CONSTRAINT ck_veiculos_marca CHECK (length(btrim(marca)) >= 2),
    CONSTRAINT ck_veiculos_modelo CHECK (length(btrim(modelo)) >= 1),
    CONSTRAINT ck_veiculos_ano CHECK (ano BETWEEN 1950 AND 2100),
    CONSTRAINT ck_veiculos_km CHECK (km BETWEEN 0 AND 3000000)
);
CREATE INDEX ix_veiculos_cliente ON veiculos (cliente_id);

-- -----------------------------------------------------------------------------
-- Peças (estoque)
-- -----------------------------------------------------------------------------
CREATE TABLE pecas (
    id             bigint GENERATED ALWAYS AS IDENTITY,
    codigo         varchar(30)   NOT NULL,
    nome           varchar(150)  NOT NULL,
    fabricante     varchar(80),
    unidade        varchar(3)    NOT NULL DEFAULT 'UN',
    preco_custo    numeric(12,2) NOT NULL DEFAULT 0,
    preco_venda    numeric(12,2) NOT NULL,
    estoque        integer       NOT NULL DEFAULT 0,
    estoque_minimo integer       NOT NULL DEFAULT 0,
    ativo          boolean       NOT NULL DEFAULT true,
    criado_em      timestamptz   NOT NULL DEFAULT now(),
    atualizado_em  timestamptz   NOT NULL DEFAULT now(),
    CONSTRAINT pk_pecas PRIMARY KEY (id),
    CONSTRAINT uq_pecas_codigo UNIQUE (codigo),
    CONSTRAINT ck_pecas_codigo CHECK (codigo ~ '^[A-Z0-9][A-Z0-9._-]{1,29}$'),
    CONSTRAINT ck_pecas_nome CHECK (length(btrim(nome)) >= 2),
    CONSTRAINT ck_pecas_unidade CHECK (unidade IN ('UN', 'PC', 'JG', 'L', 'KG', 'M')),
    CONSTRAINT ck_pecas_preco_custo CHECK (preco_custo >= 0),
    CONSTRAINT ck_pecas_preco_venda CHECK (preco_venda >= preco_custo),
    CONSTRAINT ck_pecas_estoque CHECK (estoque >= 0),
    CONSTRAINT ck_pecas_estoque_minimo CHECK (estoque_minimo >= 0)
);
CREATE INDEX ix_pecas_nome_trgm ON pecas USING gin (nome gin_trgm_ops);

-- -----------------------------------------------------------------------------
-- Ordens de serviço
-- valor_servicos e valor_pecas são mantidos por trigger a partir dos itens;
-- status só muda por sp_atualizar_status_os (a API não tem UPDATE na coluna).
-- -----------------------------------------------------------------------------
CREATE TABLE ordens_servico (
    id                 bigint GENERATED ALWAYS AS IDENTITY,
    cliente_id         bigint        NOT NULL,
    veiculo_id         bigint        NOT NULL,
    mecanico_id        bigint,
    status             varchar(16)   NOT NULL DEFAULT 'aberta',
    km_entrada         integer       NOT NULL,
    descricao_problema text          NOT NULL,
    diagnostico        text,
    valor_servicos     numeric(12,2) NOT NULL DEFAULT 0,
    valor_pecas        numeric(12,2) NOT NULL DEFAULT 0,
    desconto           numeric(12,2) NOT NULL DEFAULT 0,
    valor_total        numeric(12,2) GENERATED ALWAYS AS (valor_servicos + valor_pecas - desconto) STORED,
    previsao_entrega   date,
    aberta_em          timestamptz   NOT NULL DEFAULT now(),
    concluida_em       timestamptz,
    entregue_em        timestamptz,
    cancelada_em       timestamptz,
    criado_em          timestamptz   NOT NULL DEFAULT now(),
    atualizado_em      timestamptz   NOT NULL DEFAULT now(),
    CONSTRAINT pk_ordens_servico PRIMARY KEY (id),
    CONSTRAINT fk_os_cliente  FOREIGN KEY (cliente_id)  REFERENCES clientes (id) ON DELETE RESTRICT,
    CONSTRAINT fk_os_veiculo  FOREIGN KEY (veiculo_id)  REFERENCES veiculos (id) ON DELETE RESTRICT,
    CONSTRAINT fk_os_mecanico FOREIGN KEY (mecanico_id) REFERENCES usuarios (id) ON DELETE RESTRICT,
    CONSTRAINT ck_os_status CHECK (status IN ('aberta', 'em_andamento', 'aguardando_peca',
                                              'concluida', 'entregue', 'cancelada')),
    CONSTRAINT ck_os_km_entrada CHECK (km_entrada BETWEEN 0 AND 3000000),
    CONSTRAINT ck_os_descricao CHECK (length(btrim(descricao_problema)) >= 3),
    CONSTRAINT ck_os_valores CHECK (valor_servicos >= 0 AND valor_pecas >= 0 AND desconto >= 0),
    CONSTRAINT ck_os_desconto CHECK (desconto <= valor_servicos + valor_pecas),
    CONSTRAINT ck_os_data_entregue CHECK (status <> 'entregue' OR entregue_em IS NOT NULL),
    CONSTRAINT ck_os_data_cancelada CHECK (status <> 'cancelada' OR cancelada_em IS NOT NULL),
    CONSTRAINT ck_os_data_concluida CHECK (status NOT IN ('concluida', 'entregue') OR concluida_em IS NOT NULL)
);
-- (status, mecanico_id) atende "OS em aberto do mecânico" (status IN (...) AND
-- mecanico_id = X) com as duas colunas no Index Cond, e também os filtros só por
-- status do balcão. Medido no PostgreSQL 16: com os índices separados (status) e
-- (mecanico_id, status), o planner escolhia (status) e filtrava ~3 mil linhas.
CREATE INDEX ix_os_status_mecanico ON ordens_servico (status, mecanico_id);
CREATE INDEX ix_os_cliente         ON ordens_servico (cliente_id);
CREATE INDEX ix_os_veiculo         ON ordens_servico (veiculo_id);
CREATE INDEX ix_os_aberta_em       ON ordens_servico (aberta_em DESC);

-- -----------------------------------------------------------------------------
-- Itens de serviço (mão de obra)
-- -----------------------------------------------------------------------------
CREATE TABLE itens_servico_os (
    id             bigint GENERATED ALWAYS AS IDENTITY,
    os_id          bigint        NOT NULL,
    descricao      varchar(200)  NOT NULL,
    quantidade     numeric(8,2)  NOT NULL DEFAULT 1,
    valor_unitario numeric(12,2) NOT NULL,
    subtotal       numeric(12,2) GENERATED ALWAYS AS (round(quantidade * valor_unitario, 2)) STORED,
    criado_em      timestamptz   NOT NULL DEFAULT now(),
    atualizado_em  timestamptz   NOT NULL DEFAULT now(),
    CONSTRAINT pk_itens_servico_os PRIMARY KEY (id),
    CONSTRAINT fk_itens_servico_os FOREIGN KEY (os_id) REFERENCES ordens_servico (id) ON DELETE RESTRICT,
    CONSTRAINT ck_itens_servico_descricao CHECK (length(btrim(descricao)) >= 3),
    CONSTRAINT ck_itens_servico_quantidade CHECK (quantidade > 0),
    CONSTRAINT ck_itens_servico_valor CHECK (valor_unitario >= 0)
);
CREATE INDEX ix_itens_servico_os ON itens_servico_os (os_id);

-- -----------------------------------------------------------------------------
-- Itens de peça (só alterados via sp_adicionar_peca_os / sp_remover_peca_os)
-- -----------------------------------------------------------------------------
CREATE TABLE itens_peca_os (
    id             bigint GENERATED ALWAYS AS IDENTITY,
    os_id          bigint        NOT NULL,
    peca_id        bigint        NOT NULL,
    quantidade     integer       NOT NULL,
    valor_unitario numeric(12,2) NOT NULL,
    subtotal       numeric(12,2) GENERATED ALWAYS AS (quantidade * valor_unitario) STORED,
    criado_em      timestamptz   NOT NULL DEFAULT now(),
    atualizado_em  timestamptz   NOT NULL DEFAULT now(),
    CONSTRAINT pk_itens_peca_os PRIMARY KEY (id),
    CONSTRAINT fk_itens_peca_os   FOREIGN KEY (os_id)   REFERENCES ordens_servico (id) ON DELETE RESTRICT,
    CONSTRAINT fk_itens_peca_peca FOREIGN KEY (peca_id) REFERENCES pecas (id) ON DELETE RESTRICT,
    CONSTRAINT uq_itens_peca_os UNIQUE (os_id, peca_id),
    CONSTRAINT ck_itens_peca_quantidade CHECK (quantidade > 0),
    CONSTRAINT ck_itens_peca_valor CHECK (valor_unitario >= 0)
);
CREATE INDEX ix_itens_peca_peca ON itens_peca_os (peca_id);

-- -----------------------------------------------------------------------------
-- Pagamentos (imutáveis: a API só consulta e registra via procedure)
-- -----------------------------------------------------------------------------
CREATE TABLE pagamentos (
    id             bigint GENERATED ALWAYS AS IDENTITY,
    os_id          bigint        NOT NULL,
    valor          numeric(12,2) NOT NULL,
    forma          varchar(10)   NOT NULL,
    parcelas       smallint      NOT NULL DEFAULT 1,
    observacao     varchar(250),
    registrado_por bigint,
    pago_em        timestamptz   NOT NULL DEFAULT now(),
    criado_em      timestamptz   NOT NULL DEFAULT now(),
    CONSTRAINT pk_pagamentos PRIMARY KEY (id),
    CONSTRAINT fk_pagamentos_os      FOREIGN KEY (os_id) REFERENCES ordens_servico (id) ON DELETE RESTRICT,
    CONSTRAINT fk_pagamentos_usuario FOREIGN KEY (registrado_por) REFERENCES usuarios (id) ON DELETE RESTRICT,
    CONSTRAINT ck_pagamentos_valor CHECK (valor > 0),
    CONSTRAINT ck_pagamentos_forma CHECK (forma IN ('dinheiro', 'pix', 'debito', 'credito', 'boleto')),
    CONSTRAINT ck_pagamentos_parcelas CHECK (parcelas BETWEEN 1 AND 12 AND (parcelas = 1 OR forma = 'credito'))
);
CREATE INDEX ix_pagamentos_os      ON pagamentos (os_id);
CREATE INDEX ix_pagamentos_pago_em ON pagamentos (pago_em);

-- -----------------------------------------------------------------------------
-- Alertas de estoque (gerados pelo trigger estoque_baixo)
-- -----------------------------------------------------------------------------
CREATE TABLE alertas_estoque (
    id                bigint GENERATED ALWAYS AS IDENTITY,
    peca_id           bigint      NOT NULL,
    estoque_no_alerta integer     NOT NULL,
    estoque_minimo    integer     NOT NULL,
    criado_em         timestamptz NOT NULL DEFAULT now(),
    resolvido_em      timestamptz,
    CONSTRAINT pk_alertas_estoque PRIMARY KEY (id),
    CONSTRAINT fk_alertas_peca FOREIGN KEY (peca_id) REFERENCES pecas (id) ON DELETE RESTRICT,
    CONSTRAINT ck_alertas_estoque CHECK (estoque_no_alerta >= 0 AND estoque_minimo >= 0),
    CONSTRAINT ck_alertas_resolucao CHECK (resolvido_em IS NULL OR resolvido_em >= criado_em)
);
-- No máximo um alerta em aberto por peça.
CREATE UNIQUE INDEX uq_alertas_aberto_por_peca ON alertas_estoque (peca_id) WHERE resolvido_em IS NULL;

-- -----------------------------------------------------------------------------
-- Auditoria (somente inserção: ver triggers em 04 e privilégios em 07)
-- -----------------------------------------------------------------------------
CREATE TABLE auditoria (
    id            bigint GENERATED ALWAYS AS IDENTITY,
    tabela        varchar(63) NOT NULL,
    operacao      char(1)     NOT NULL,
    registro_id   bigint,
    usuario_app   varchar(160),
    usuario_db    name        NOT NULL DEFAULT session_user,
    dados_antigos jsonb,
    dados_novos   jsonb,
    ocorrido_em   timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT pk_auditoria PRIMARY KEY (id),
    CONSTRAINT ck_auditoria_operacao CHECK (operacao IN ('I', 'U', 'D'))
);
CREATE INDEX ix_auditoria_registro ON auditoria (tabela, registro_id);
CREATE INDEX ix_auditoria_ocorrido ON auditoria (ocorrido_em DESC);

-- -----------------------------------------------------------------------------
-- Sincronizações do app do mecânico (idempotência do /api/sync)
-- -----------------------------------------------------------------------------
CREATE TABLE sincronizacoes (
    id                    uuid         NOT NULL,
    usuario_id            bigint       NOT NULL,
    tipo                  varchar(12)  NOT NULL,
    os_id                 bigint,
    sucesso               boolean      NOT NULL,
    mensagem              varchar(300),
    criado_no_dispositivo timestamptz,
    processado_em         timestamptz  NOT NULL DEFAULT now(),
    CONSTRAINT pk_sincronizacoes PRIMARY KEY (id),
    CONSTRAINT fk_sincronizacoes_usuario FOREIGN KEY (usuario_id) REFERENCES usuarios (id) ON DELETE RESTRICT,
    CONSTRAINT ck_sincronizacoes_tipo CHECK (tipo IN ('status', 'diagnostico', 'peca'))
);
CREATE INDEX ix_sincronizacoes_usuario ON sincronizacoes (usuario_id, processado_em DESC);
