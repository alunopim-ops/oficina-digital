# Oficina Digital

Sistema de gestão da **Torque Certo Auto Center** (11 colaboradores). Substitui a OS em papel e o estoque em planilha.

- **Banco**: PostgreSQL 16. As regras críticas ficam no próprio banco: estoque, saldo, transições de status, quilometragem e auditoria.
- **API**: ASP.NET Core 10 (minimal API; migrado do 8, que saiu do suporte em 10/11/2026) em camadas Domain / Application / Infrastructure / Api, com Npgsql e SQL parametrizado, sem ORM.
- **Painel web**: JavaScript puro, voltado para balcão e gerência.
- **App do mecânico**: PWA com fila offline e sincronização via `/api/sync`.
- **Infra**: Docker em dois estágios, docker-compose (db, api, nginx) e GitHub Actions.

> ⚠️ **Senha e PIN de demonstração.** O seed cria `admin@oficina.local`, `atendente@oficina.local` e `mecanico@oficina.local`, todos com a senha **`senhaforte123`** e o PIN de ponto **`1234`**. Troque os dois em **Equipe** (painel do admin). Ela é pública porque está neste README. **Troque as três senhas (ou desative os usuários) antes de qualquer uso real.** Veja [Trocar as senhas de demonstração](#trocar-as-senhas-de-demonstração).

---

## Estrutura

```
db/
  init/            scripts aplicados em ordem na criação do banco
    01_extensoes_e_papeis.sql   pg_trgm, papéis oficina_dono/app/relatorio
    02_funcoes_base.sql         validação de CPF/CNPJ, máquina de estados
    03_tabelas.sql              tabelas, CHECK, FKs, índices (GIN pg_trgm)
    04_triggers.sql             valida_pagamento, estoque_baixo, km_veiculo, auditoria, atualizado_em…
    05_procedures.sql           sp_adicionar/remover_peca_os, sp_registrar_pagamento, sp_atualizar_status_os…
    06_views.sql                faturamento, estoque crítico, OS por status
    07_privilegios.sql          privilégio mínimo
    08_seed.sql                 dados de demonstração
    09_ponto.sql                controle de ponto (aditivo)
    10_pin_ponto.sql            PIN de ponto por usuário (aditivo)
    11_nome_social.sql          nome social de clientes e usuários (aditivo)
    99_papeis_login.sh          papéis de LOGIN com senha vinda do ambiente
  tests/           testes psql (00_helpers + 01..08 + 90_desempenho_indices) e executar_testes.sh/.ps1
backend/
  src/OficinaDigital.Domain          entidades (OrdemServico, Peca, MarcacaoPonto, JornadaTrabalho),
                                     State (EstadoOs), Strategy (FormaPagamento), value objects (Dinheiro, Placa, Documento)
  src/OficinaDigital.Application     contratos, validadores, serviços de aplicação (ServicoOrdemServico), portas
  src/OficinaDigital.Infrastructure  Npgsql, repositórios, PBKDF2
  src/OficinaDigital.Api             endpoints, JWT, rate limit, cabeçalhos, health checks, monitoramento
  tests/OficinaDigital.Tests         xUnit (domínio, validação, monitoramento, nome social…)
  tests/e2e/fluxo-completo.mjs       ponta a ponta (API real + PostgreSQL real)
  Dockerfile
web/               painel (index.html, css/, js/, tests/ em jsdom)
mobile/            app do mecânico (PWA: manifest, sw.js, ícones, js/, tests/)
deploy/            docker-compose.yml, nginx.conf, servidor-local.mjs, iniciar-local.ps1
  monitoramento/   prometheus.yml e provisionamento do Grafana (perfil "monitoramento")
.github/workflows/ci.yml
.env.example  .gitignore  .gitattributes
```

---

## Como executar

### Com Docker (recomendado)

```bash
cp .env.example .env          # troque TODAS as senhas e a JWT_CHAVE
docker compose -f deploy/docker-compose.yml --env-file .env up -d --build
```

- Painel: <http://localhost:8080>
- App do mecânico: <http://localhost:8080/mecanico/>. Pode ser instalado no celular. A instalação e o service worker exigem HTTPS fora de `localhost`.
- Saúde: <http://localhost:8080/health> e <http://localhost:8080/health/ready>

O banco é criado a partir de `db/init` **somente na primeira subida**, com o volume vazio. Para recriar: `docker compose -f deploy/docker-compose.yml down -v`.

### Sem Docker, no Windows (piloto / desenvolvimento)

Requisitos: PostgreSQL 16 instalado, .NET 10 SDK, Node.js 20+ e o `.env` preenchido.

```powershell
# Primeira vez: cria o banco "oficina" (com o seed) e os papéis de login com as senhas do .env.
# Pede a senha do superusuário postgres. Um banco "oficina" existente nunca é apagado.
powershell -ExecutionPolicy Bypass -File deploy\iniciar-local.ps1 -CriarBanco

# Demais vezes:
powershell -ExecutionPolicy Bypass -File deploy\iniciar-local.ps1
```

O script compila e sobe a API em `127.0.0.1:5090` e o `deploy/servidor-local.mjs`, que faz o papel do nginx: entrega o painel e o app, repassa `/api` e aplica os mesmos cabeçalhos de segurança. Ele mostra os endereços:

- Painel: <http://localhost:8080/>
- App do mecânico: <http://localhost:8080/mecanico/>
- Pelo celular, na mesma rede Wi-Fi: `http://<IP do computador>:8080/mecanico/`. Na primeira vez, o Windows pergunta se libera o Node.js no firewall; permita **só em rede privada**.

**Limite do acesso por HTTP pelo celular:** o navegador só ativa service worker, instalação do PWA e modo offline em HTTPS (ou `localhost`). Por `http://IP` o app funciona online, mas não funciona sem rede nem pode ser instalado. Para testar o offline no Android sem HTTPS, use o Chrome com `chrome://flags/#unsafely-treat-insecure-origin-as-secure` apontando para o endereço do computador. Isso é só para teste; em produção, use HTTPS.

`Ctrl+C` encerra o servidor local e a API.

### Trocar as senhas de demonstração

Entre como `admin@oficina.local` e altere cada usuário por `PUT /api/usuarios/{id}`, enviando o campo `senha`: de 10 a 128 caracteres, com letras e números. Se não forem usados, desative-os com `"ativo": false`. Um usuário desativado perde o acesso na hora: a API confere `ativo` e `perfil` a cada requisição, sem esperar o token expirar.

---

## Decisões de arquitetura

### O banco como guardião das regras

| Regra | Onde |
|---|---|
| Estoque nunca negativo; peça entra/sai da OS travando as linhas (`FOR UPDATE`) | `sp_adicionar_peca_os`, `sp_remover_peca_os`, `ck_pecas_estoque` |
| Pagamento não ultrapassa o saldo; pagamentos concorrentes são serializados pela trava da OS | trigger `valida_pagamento` |
| Total da OS (desconto, remoção de item) nunca fica abaixo do já pago | trigger `fn_os_total_cobre_pagamentos` |
| Só transições de status válidas; cancelar devolve o estoque; entregar exige quitação; OS com pagamento não é cancelada | `sp_atualizar_status_os` + `fn_transicao_status_valida` |
| Quilometragem nunca diminui; abrir OS atualiza o km do veículo | trigger `km_veiculo` |
| Alerta de estoque ao atingir o mínimo, com no máximo 1 alerta aberto por peça e resolução automática na reposição | trigger `estoque_baixo` + índice único parcial |
| CPF/CNPJ válidos por dígito verificador, incluindo o **CNPJ alfanumérico** em vigor desde 07/2026 | `fn_documento_valido` em CHECK |
| Auditoria de INSERT/UPDATE/DELETE com o usuário da aplicação, sem `senha_hash` | trigger `auditoria` |

A ordem de travamento é sempre `ordens_servico → itens_peca_os → pecas`, para evitar deadlock.

**Usuário da aplicação no banco.** Cada requisição abre uma transação e executa `set_config('app.usuario', '<email> (#id)', true)`. O `true` limita o valor à transação, então ele não vaza para outra requisição que reutilize a conexão do pool. O trigger de auditoria lê esse valor e grava também o `session_user`.

### Privilégio mínimo

| Papel | Pode | Não pode |
|---|---|---|
| `oficina_dono` (NOLOGIN, não superusuário) | dono dos objetos; as funções `SECURITY DEFINER` rodam como ele | — |
| `oficina_app` (API, via login `oficina_api`) | ler o necessário; escrever só nas colunas editáveis; `EXECUTE` nas procedures | alterar `estoque`, `status`, valores da OS, itens de peça e pagamentos diretamente; ler `senha_hash` (usa `fn_credenciais_usuario`); gravar/alterar/excluir auditoria; criar objetos |
| `oficina_relatorio` (BI, via login `oficina_bi`, sessão somente leitura) | `SELECT` nas views `vw_*` | ler tabelas, executar procedures |

**Auditoria somente de inserção.** As linhas entram apenas pelo trigger. Ninguém tem `UPDATE`, `DELETE` ou `TRUNCATE` na tabela, e um trigger bloqueia essas operações até para o dono. O superusuário consegue desligar triggers; por isso, guarde backups da auditoria fora do banco, se exigido.

Nenhuma rotina é executável por `PUBLIC` (`ALTER DEFAULT PRIVILEGES … REVOKE EXECUTE`).

### API

- **Camadas**:
  - Domain: regras puras.
  - Application: contratos, validação e portas, sem dependência de banco.
  - Infrastructure: Npgsql e PBKDF2.
  - Api: HTTP.
- **SQL sempre parametrizado** (`@parametro`). Nas leituras, o PostgreSQL já devolve o JSON (`json_agg`/`json_build_object`), o que elimina o mapeamento manual sem usar ORM. O único SQL montado dinamicamente é o `SET` do `PATCH /api/os/{id}`, com nomes de coluna fixos no código e valores parametrizados.
- **JSON em snake_case**. Campos desconhecidos no corpo são rejeitados com 400.
- **Erros do PostgreSQL → HTTP** (`TradutorErroBanco`):

  | SQLSTATE | HTTP | Observação |
  |---|---|---|
  | P0001 | 400 | mensagem de negócio, em português, escrita nas procedures/triggers |
  | P0002 | 404 | |
  | 23505, 23503 | 409 | texto amigável pelo nome da restrição; a mensagem interna do PostgreSQL nunca é exposta |
  | 23514 | 400 | idem |
  | 40001/40P01/55P03 | 409 | conflito de concorrência |
  | demais | 500 | detalhes só no log |

- **Erros do domínio → HTTP** (`ManipuladorExcecoes`): `RegraDeNegocioException` → 400 ("Regra de negócio violada", com o campo quando houver); `RecursoNaoEncontradoException` → 404. As mensagens do domínio são **as mesmas do banco**, então o cliente recebe o mesmo texto, venha a recusa da API ou do PostgreSQL.

### Arquitetura do domínio

O domínio (`OficinaDigital.Domain`) não depende de banco nem de HTTP. As entidades têm **construtor privado**, são criadas por métodos de fábrica (`Abrir`, `Reconstituir`, `Registrar`, `Criar`) e **não têm setters públicos**: o estado só muda por métodos com nome de negócio, que validam antes de mudar.

**O banco continua sendo a palavra final.** A Application carrega a entidade (`ObterParaRegrasAsync`, `ObterParaEstoqueAsync`), pede ao domínio para validar e só então chama a procedure. Se a validação passar e o banco recusar (por exemplo, por concorrência), vale a recusa do banco. Validar antes serve para responder cedo, com a mesma mensagem, sem ida ao banco desnecessária.

| Tipo | Responsabilidade |
|---|---|
| `OrdemServico` | `AlterarStatus`, `AplicarDesconto`, `RegistrarPagamento`, `PodeSerEntregue`, `GarantirQueAceitaItens`, `AtribuirMecanico`; calcula `ValorTotal` e `Saldo` |
| `EstadoOs` (**State**) | uma classe selada por status: `EstadoAberta`, `EstadoEmAndamento`, `EstadoAguardandoPeca`, `EstadoConcluida`, `EstadoEntregue`, `EstadoCancelada`. Cada estado sabe para onde pode ir (`PodeIrPara`), se aceita itens e pagamento, e valida a própria entrada: entregue exige saldo zero; cancelada exige nenhum pagamento. Um teste compara as transições com `fn_transicao_status_valida` de `02_funcoes_base.sql` |
| `FormaPagamento` (**Strategy**) | `PagamentoEmDinheiro`, `PagamentoPix`, `PagamentoDebito`, `PagamentoCredito`, `PagamentoBoleto`. A regra de parcelas fica na estratégia: só o crédito aceita de 2 a 12 |
| `Peca` | `BaixarEstoque` (nunca negativo, não baixa peça inativa), `DarEntrada` (1 a 100.000), `EstaAbaixoDoMinimo` |
| `JornadaTrabalho` / `MarcacaoPonto` | jornada válida (ordem dos horários, tolerância de 0 a 30 min, almoço); situação da marcação (no horário, atrasada, antecipada) e minutos de atraso |
| `Dinheiro`, `Placa`, `Documento` (value objects) | valor monetário não negativo com 2 casas; placa antiga ou Mercosul normalizada; CPF/CNPJ (inclusive alfanumérico) com dígito verificador |

```mermaid
classDiagram
    direction LR
    class OrdemServico {
        -OrdemServico()
        +long Id
        +EstadoOs Estado
        +decimal Desconto
        +decimal ValorPago
        +long? MecanicoId
        +decimal ValorTotal
        +decimal Saldo
        +Abrir(id, mecanicoId)$ OrdemServico
        +Reconstituir(...)$ OrdemServico
        +AlterarStatus(EstadoOs novo)
        +AplicarDesconto(decimal valor)
        +RegistrarPagamento(decimal valor, FormaPagamento forma, int parcelas)
        +PodeSerEntregue() bool
        +GarantirQueAceitaItens()
        +AtribuirMecanico(long? id)
    }
    class EstadoOs {
        <<abstract>>
        +string Codigo
        +string Rotulo
        +bool AceitaItens
        +bool AceitaPagamento
        +bool Final
        +PodeIrPara(EstadoOs destino) bool
        #ValidarEntrada(OrdemServico os)
        +De(string codigo)$ EstadoOs
    }
    EstadoOs <|-- EstadoAberta
    EstadoOs <|-- EstadoEmAndamento
    EstadoOs <|-- EstadoAguardandoPeca
    EstadoOs <|-- EstadoConcluida
    EstadoOs <|-- EstadoEntregue
    EstadoOs <|-- EstadoCancelada
    class FormaPagamento {
        <<abstract>>
        +string Codigo
        +Validar(decimal valor, int parcelas)
        #ValidarParcelas(int parcelas)
        +De(string codigo)$ FormaPagamento
    }
    FormaPagamento <|-- PagamentoEmDinheiro
    FormaPagamento <|-- PagamentoPix
    FormaPagamento <|-- PagamentoDebito
    FormaPagamento <|-- PagamentoCredito
    FormaPagamento <|-- PagamentoBoleto
    class Peca {
        -Peca()
        +int Estoque
        +int EstoqueMinimo
        +bool Ativa
        +BaixarEstoque(int quantidade)
        +DarEntrada(int quantidade)
        +EstaAbaixoDoMinimo() bool
    }
    class JornadaTrabalho {
        +Criar(...)$ JornadaTrabalho
        +Padrao()$ JornadaTrabalho
        +HorarioPrevisto(tipo) TimeOnly
    }
    class MarcacaoPonto {
        +Registrar(tipo, hora, JornadaTrabalho)$ MarcacaoPonto
        +SituacaoMarcacao Situacao
        +int MinutosAtraso
    }
    class Dinheiro { <<value object>> }
    class Placa { <<value object>> }
    class Documento { <<value object>> }
    OrdemServico --> EstadoOs : estado atual
    OrdemServico ..> FormaPagamento : RegistrarPagamento
    MarcacaoPonto --> JornadaTrabalho : horário previsto
    ServicoOrdemServico ..> OrdemServico : valida antes da procedure
    ServicoOrdemServico ..> Peca
```

### Monitoramento

- **Logs em JSON** (`AddJsonConsole`, UTC, com escopos): uma linha por evento, pronta para Loki, Elastic ou CloudWatch.
- **ID de correlação**: a API aceita `X-Correlation-Id` (1 a 64 caracteres `A-Z a-z 0-9 . _ -`); se faltar ou for inválido, gera um. O ID volta no cabeçalho da resposta, vira o `TraceIdentifier`, é etiquetado na `Activity` e entra no escopo de **todas** as linhas de log da requisição (`"CorrelationId"`). Para rastrear uma reclamação, basta pedir o ID e filtrar o log por ele.
- **Nunca vão para o log**: senha, PIN, token e hash. A API não registra corpo de requisição nem o cabeçalho `Authorization`; um teste xUnit envia login e ponto com senha, PIN e token conhecidos (e com uma senha de banco na string de conexão) e confere que nenhum deles aparece no log capturado; o log real do teste de ponta a ponta foi varrido (0 ocorrências de senhas, PINs, tokens `eyJ…` ou `PBKDF2`).
- **Métricas (OpenTelemetry → `/metrics`, formato Prometheus)**:
  - HTTP: `http_server_request_duration_seconds` (histograma por `http_route`, método e `http_response_status_code`: dá requisições por rota, status e latência p95);
  - runtime .NET: `dotnet_process_memory_working_set_bytes`, GC, thread pool, exceções etc.;
  - negócio (`Meter "OficinaDigital"`): `oficina_os_abertas_total`, `oficina_pagamentos_registrados_total{forma}`, `oficina_pagamentos_valor_reais_total{forma}`, `oficina_sync_operacoes_total{tipo,resultado}` com `resultado` = aplicada, duplicada, rejeitada ou pendente. Contadores do OpenTelemetry só aparecem depois do primeiro evento.
- **Por que um leitor próprio**: o exportador oficial `OpenTelemetry.Exporter.Prometheus.AspNetCore` só existe em versão *beta* (1.21.0-beta.1). Para usar apenas pacotes estáveis (`OpenTelemetry.Extensions.Hosting`, `Instrumentation.AspNetCore` e `Instrumentation.Runtime` 1.21.0), a API tem um leitor pequeno (`Monitoramento/LeitorPrometheus.cs`) que converte as métricas do SDK para o texto do Prometheus 0.0.4, seguindo a convenção de nomes OpenTelemetry → Prometheus; o formato é coberto por testes.
- **`/metrics` não é público**: o nginx (`location ^~ /metrics { return 404; }`) e o `servidor-local.mjs` respondem 404, e a própria API recusa (404) qualquer pedido a `/metrics` que chegue com `X-Forwarded-For`/`X-Real-IP`, ou seja, que passou por um proxy. Só quem está na rede interna (o Prometheus do compose) ou no próprio servidor (`http://127.0.0.1:5090/metrics`) lê as métricas.
- **Prometheus e Grafana (opcional)**: perfil `monitoramento` do compose, com Prometheus `v3.16.0` e Grafana OSS `13.0.2`, os dois publicados só em `127.0.0.1` (portas 9090 e 3000). O Grafana já sobe com a fonte de dados e o dashboard "Oficina Digital — API" (OS abertas, pagamentos e valor em 24 h, erros 5xx, requisições por rota e status, latência p95, sincronização offline por resultado e memória). Defina `GRAFANA_SENHA` no `.env`.

  ```bash
  docker compose -f deploy/docker-compose.yml --env-file .env --profile monitoramento up -d
  ```

### Nome social

- `clientes` e `usuarios` ganharam a coluna opcional `nome_social` (até 120 caracteres; se informada, pelo menos 2). A API valida o mesmo limite e devolve 400 no campo `nome_social`.
- **O nome social é o nome exibido em todo lugar**: listas, selects, OS, pagamentos, controle de ponto, saudação do painel e do app, tela de ponto e o nome que volta no login (`fn_credenciais_usuario` devolve `coalesce(nome_social, nome)`). As listas trazem `nome_exibicao`.
- **O nome civil só aparece no cadastro** (formulários de Clientes e Equipe, com os campos "Nome civil" e "Nome social (opcional)"). Apagar o nome social volta a exibir o nome civil.
- A busca de clientes e de OS também encontra pelo nome social (índice `ix_clientes_nome_social_trgm`).
- Linguagem neutra onde era simples: "Boas-vindas", menu **Equipe** (antes "Funcionários"), "Meu painel", "equipe de mecânica".
- **Banco já existente:** `db/init/11_nome_social.sql` é autocontido, idempotente e só acrescenta (colunas, CHECK, índice, views e privilégios). Aplique depois do 09 e do 10:

  ```powershell
  psql -h 127.0.0.1 -U postgres -d oficina -v ON_ERROR_STOP=1 -1 -f db/init/11_nome_social.sql
  ```

### Segurança

- **Senhas**: PBKDF2-HMAC-SHA256, 210.000 iterações, salt de 16 bytes, chave de 32 bytes e comparação em tempo constante. Hashes com parâmetros antigos são refeitos no login. Com e-mail inexistente, o login calcula um hash fictício, para não revelar pelo tempo de resposta quais e-mails existem.
- **JWT**: HS256 com chave de no mínimo 32 bytes vinda do ambiente; a API não sobe sem ela. Valida emissor, audiência, expiração (8 h) e algoritmo (`alg=none` é recusado). O perfil e o status ativo são revalidados a cada requisição.
- **Perfis**:
  - `admin`: tudo.
  - `atendente`: balcão (clientes, veículos, peças, OS, pagamentos, relatórios).
  - `mecanico`: **só as próprias OS**, com filtro aplicado no SQL; OS de outro mecânico responde 404. Altera só o status (em andamento, aguardando peça, concluída), o diagnóstico e as peças.
- **Limite de login**: 8 por minuto por IP na API (429 com `Retry-After`) e uma segunda camada no nginx. O IP real só é aceito de `X-Forwarded-For` vindo da rede interna do compose, e o nginx sobrescreve esse cabeçalho.
- **Cabeçalhos**: CSP sem `unsafe-inline` (o front não tem script nem estilo inline), `X-Frame-Options`, `nosniff`, `Referrer-Policy`, `Permissions-Policy`, COOP/CORP e `Cache-Control: no-store` na API. O `Server` é removido. O HSTS fica comentado no nginx até haver HTTPS.
- **XSS**: toda saída dinâmica no painel e no app passa por `esc()`. Mensagens de erro entram como `textContent`.
- **Containers**: a API roda como usuário sem privilégios (`APP_UID`), com sistema de arquivos somente leitura, `cap_drop: ALL` e `no-new-privileges`. O nginx usa a imagem *unprivileged*.

### Modo offline (app do mecânico)

1. Cada ação (status, diagnóstico, peça) vira uma operação com **UUID gerado no aparelho** e entra na fila `mfila`, no `localStorage`.
2. A sincronização envia lotes de até 50 para `POST /api/sync`. O servidor aplica cada operação em transação própria, junto com o registro em `sincronizacoes` (PK = UUID). Por isso, **reenviar nunca duplica**.
3. O resultado de cada operação é tratado assim:
   - **definitivo** (aplicada, ou rejeitada por regra, por exemplo estoque insuficiente): sai da fila. A rejeição aparece para o mecânico.
   - **temporário** (sem rede, 5xx): fica na fila, na mesma ordem, e o lote para ali.
4. As operações guardam o mecânico que as criou e só são enviadas com o token dele.
5. O token do app fica em **`mtoken`**, separado do `token` do painel: sair de um não derruba o outro.
6. **Atualização automática**: a lista "Minhas OS" é recarregada a cada minuto, ao voltar para o app e pelo botão "Atualizar". Isso acontece sem mover o foco nem reler a página no leitor de tela. OS recém-atribuídas aparecem marcadas como "Nova" e são anunciadas. Na tela de detalhe a página não é redesenhada, para não atrapalhar quem está digitando. Só aparecem OS **atribuídas ao mecânico**; o painel destaca as que estão "Sem mecânico" e tem um indicador e um filtro para elas.
7. O service worker guarda só o *shell* (HTML/CSS/JS/ícones) e **nunca** intercepta `/api/`. Os dados offline (OS do próprio mecânico e catálogo de peças) são o mínimo necessário e são apagados ao sair.

### Controle de ponto

- **Onde bater:** o mecânico usa a aba **"Bater ponto"** do app; atendente e admin usam **"Meu ponto"** no painel. São quatro marcações por dia, nesta ordem: entrada, saída para almoço, volta do almoço e saída.
- **Jornada padrão:** entrada 08:00, almoço de 1h (11:30–12:30) e saída 17:00, ou seja, 8h por dia, com tolerância de 5 min por marcação (como o art. 58 §1º da CLT). O admin altera em **Controle de ponto → Jornada padrão**.
- **Cada pessoa da equipe com o próprio usuário e PIN.** O admin cadastra em **Equipe** (nome civil, nome social opcional, e-mail de login, perfil, senha e PIN de ponto de 4 a 6 dígitos), troca senha ou PIN e desativa quem sai.
- **PIN ao bater ponto.** A marcação é do usuário logado e só é registrada com o PIN dele. Mesmo num celular aberto por outra pessoa, ninguém bate pelo colega.
  - O PIN é guardado com hash PBKDF2 e a API nem lê a coluna: usa `fn_pin_usuario`.
  - Hashes nunca vão para a auditoria nem para a lista de funcionários.
  - **5 PINs errados seguidos bloqueiam por 15 minutos.** O admin vê "Bloqueado até HH:MM" e libera definindo um PIN novo.
  - Há também um limite de 20 tentativas por minuto por usuário.
- **Quem está batendo:** a tela de ponto mostra o nome do funcionário logado ("Ponto de …"), e a confirmação repete o nome ("Entrada de … registrada às 08:02"). Num celular compartilhado, o botão **"Não sou eu"** encerra a sessão para a pessoa entrar com o próprio usuário.
- **Horário do servidor, nunca o do aparelho.** Por isso o ponto exige internet e não entra na fila offline.
- **Sem fraude por toque duplo ou pelo corpo da requisição.** A tela envia o tipo que mostrou; se não for o esperado, o banco recusa. O funcionário vem sempre do token: ninguém bate ponto por outra pessoa.
- **Marcações imutáveis.** Ninguém altera nem apaga, nem o admin, nem o superusuário (trigger). Esquecimentos são corrigidos pelo admin *incluindo* uma marcação de **ajuste**, com justificativa obrigatória. Ela aparece marcada como ajuste e vai para a auditoria.
- **Atrasos estáveis.** Cada marcação grava o horário previsto e a tolerância da época; mudar a jornada não altera atrasos passados.
- **Painel do admin (Controle de ponto):**
  - resumo por funcionário: dias, dias com atraso, total de atraso, saídas antecipadas, dias incompletos e horas trabalhadas;
  - tabela por dia com o **horário de cada marcação**, atrasos destacados ("+17 min") e situação;
  - filtro "só atrasos e irregularidades".
- **Banco já existente:** `db/init/09_ponto.sql` (ponto) e `db/init/10_pin_ponto.sql` (PIN) são autocontidos e só acrescentam estruturas. Para instalar num banco em uso, rode `psql -d oficina -f db/init/09_ponto.sql` e depois `psql -d oficina -f db/init/10_pin_ponto.sql`.
- **Aspecto legal:** com 11 funcionários, o controle de ponto não é obrigatório (a CLT, art. 74 §2º, exige a partir de 20). Este é um controle interno; ele **não é um REP-P certificado** nos termos da Portaria MTP 671/2021 (não gera AFD nem comprovante assinado). Se a oficina passar de 20 funcionários ou quiser valor de prova formal, isso precisa ser revisto.

### Acessibilidade (WCAG 2.1)

Link "Pular para o conteúdo", `lang="pt-BR"`, todos os campos com `<label>`, regiões `aria-live` (polite para anúncios, `role="alert"` para erros), foco levado ao título a cada troca de tela, `aria-current` no menu, erros por campo com `aria-invalid`/`aria-describedby`, tabelas com `caption`/`th scope`, alvo de toque ≥ 44 px, foco visível, `prefers-reduced-motion`, **alto contraste** (`aria-pressed`) e **ajuste de fonte** (87,5 % a 150 %) salvos no navegador.

---

## API

Todas as rotas `/api/*` exigem JWT (`Authorization: Bearer …`), exceto o login. Os perfis aparecem entre colchetes.

| Método e rota | Perfis | Descrição |
|---|---|---|
| `POST /api/auth/login` | público (8/min/IP) | `{email, senha}` → `{token, expira_em, usuario}` |
| `GET /api/auth/eu` | todos | usuário do token |
| `GET/POST /api/usuarios`, `PUT /api/usuarios/{id}` | GET: balcão; escrita: admin | `?perfil=mecanico`; corpo aceita `nome_social` (opcional, até 120); a lista traz `nome`, `nome_social` e `nome_exibicao` |
| `GET/POST /api/clientes`, `GET/PUT/DELETE /api/clientes/{id}` | balcão (DELETE: admin) | `?busca=` nome ou nome social (pg_trgm) ou CPF/CNPJ; corpo aceita `nome_social` (opcional, até 120); a lista traz `nome_exibicao` |
| `GET/POST /api/veiculos`, `GET/PUT/DELETE /api/veiculos/{id}` | balcão (DELETE: admin) | `?cliente_id=&placa=` |
| `GET /api/pecas`, `GET /api/pecas/{id}` | todos | `?busca=&ativas=` |
| `POST/PUT /api/pecas…`, `POST /api/pecas/{id}/entrada`, `GET /api/pecas/alertas` | balcão | entrada via `sp_entrada_estoque` |
| `GET /api/os`, `GET /api/os/{id}` | todos (mecânico: só as suas) | `?status=aberta,em_andamento&busca=` |
| `POST /api/os` | balcão | abre OS |
| `PATCH /api/os/{id}` | todos (mecânico: só `diagnostico`) | diagnóstico, mecânico, desconto, previsão |
| `POST /api/os/{id}/status` | todos (mecânico: status permitidos) | `sp_atualizar_status_os` |
| `POST/DELETE /api/os/{id}/servicos[/{item}]` | balcão | itens de mão de obra |
| `POST /api/os/{id}/pecas` | todos (mecânico: só as suas) | `sp_adicionar_peca_os` |
| `DELETE /api/os/{id}/pecas/{pecaId}?quantidade=` | balcão | `sp_remover_peca_os` |
| `GET/POST /api/pagamentos` | balcão | POST → `sp_registrar_pagamento` (INOUT `p_id`) |
| `GET /api/painel` | todos | indicadores (mecânico: só as suas OS) |
| `GET /api/relatorios/faturamento?de=&ate=`, `/faturamento/mensal`, `/estoque-critico`, `/os-por-status` | balcão | views de relatório |
| `GET /api/auditoria?tabela=&registro_id=` | admin | trilha de auditoria |
| `POST /api/sync` | todos | lote offline `{operacoes:[{id, tipo, os_id, …}]}` |
| `GET /api/ponto/hoje` | todos | jornada, marcações de hoje do próprio usuário e a próxima esperada |
| `POST /api/ponto` | todos | `{tipo, origem: "app"\|"painel"}`: bate o **próprio** ponto com o horário do servidor (`sp_registrar_ponto`) |
| `GET /api/ponto/jornada`, `PUT /api/ponto/jornada` | GET: todos; PUT: admin | jornada padrão e tolerância |
| `GET /api/ponto/relatorio?de=&ate=&usuario_id=&somente_irregulares=` | admin | horas, atrasos e horário de cada marcação |
| `POST /api/ponto/ajustes` | admin | inclui marcação esquecida com justificativa (`sp_ajustar_ponto`) |
| `GET /health`, `GET /health/ready` | público | liveness / readiness (banco) |
| `GET /metrics` | só rede interna (404 pelo nginx/proxy) | métricas no formato Prometheus |

Nomes de pessoas (`cliente_nome`, `mecanico_nome`, `cliente.nome`, `mecanico.nome`, `registrado_por`, `nome` no ponto e no login) já vêm como **nome de exibição** (nome social, se houver). Toda resposta traz `X-Correlation-Id`.

---

## Testes

| Suíte | Comando | O que cobre |
|---|---|---|
| Banco | `PGHOST=… PGUSER=postgres PGPASSWORD=… bash db/tests/executar_testes.sh` | **01** restrições (CHECK, UNIQUE, FK, CPF/CNPJ); **02** procedures (estoque, travas, INOUT, transições, cancelamento devolvendo estoque, entrega exigindo quitação); **03** triggers (pagamento × saldo, alertas, km, auditoria imutável, `atualizado_em`, totais); **04** privilégios de `oficina_app` e `oficina_relatorio`; **05** views; **06** ponto; **07** PIN; **08** nome social (colunas, CHECK, login, views, privilégios por coluna, busca); **90** ganho dos índices com `EXPLAIN ANALYZE` (50 mil clientes, 20 mil peças, 30 mil OS; compara com e sem índice e exige que o planner use o índice e que ele seja mais rápido) |
| API | `cd backend && dotnet test` | cada entidade, estado (State) e estratégia (Strategy) do domínio; value objects; máquina de estados **comparada com o SQL** de `02_funcoes_base.sql`; `ServicoOrdemServico` (valida antes da procedure); validadores; PBKDF2 (inclusive os hashes do seed); tradutor de erros; serviço de sync; monitoramento (correlação, `/metrics`, bloqueio por proxy, logs JSON sem segredos, formato Prometheus); nome social |
| Painel | `cd web && npm ci && npm test` | `esc()`/XSS com payloads reais, cliente HTTP (token, 401, erros por campo), acessibilidade do HTML/CSS, telas, fluxo de login e bloqueio de rotas por perfil, nome social em listas, selects e formulários, saudação (jsdom) |
| App | `cd mobile && npm ci && npm test` | fila offline (ordem, lotes, idempotência, rejeições, concorrência, dono), chave `mtoken`, manifesto, ícones, service worker (em `vm`), fluxo offline → online, saudação e ponto com o nome social (jsdom) |
| Ponta a ponta | `node backend/tests/e2e/fluxo-completo.mjs http://127.0.0.1:5090` | API real + PostgreSQL real, pelos 3 perfis: login, clientes, veículos, peças/estoque, OS completa, isolamento do mecânico, `/api/sync` (inclusive idempotência), pagamentos (inclusive concorrentes), cancelamento, relatórios, auditoria, ponto e PIN, usuários, nome social, cabeçalhos e limite de login. Exige banco **recém-criado** com `db/init` e a API conectada como `oficina_api` (outro papel de login: defina `E2E_PAPEL_DB`). |

No Windows, com o PostgreSQL 16 instalado (sem bash), use o executor em PowerShell, que faz o mesmo que o `.sh`:

```powershell
$env:PGHOST = 'localhost'; $env:PGUSER = 'postgres'; $env:PGPASSWORD = '<senha do postgres>'
powershell -ExecutionPolicy Bypass -File db\tests\executar_testes.ps1
```

Os dois executores criam no servidor os papéis `oficina_dono`, `oficina_app` e `oficina_relatorio` (sem login) e o banco `oficina_teste`, que é recriado a cada execução.

Rodar os testes do banco num PostgreSQL 16 descartável (o script cria e recria o banco `oficina_teste`):

```bash
docker run -d --name pg-teste -e POSTGRES_PASSWORD=teste -v "$PWD/db:/db:ro" postgres:16
until docker exec pg-teste pg_isready -U postgres; do sleep 1; done
docker exec -e PGUSER=postgres pg-teste bash /db/tests/executar_testes.sh
docker rm -f pg-teste
```

---

## O que foi executado e o que não foi

**Migração para o .NET 10 (28/11/2026).** O backend agora compila para `net10.0`, com Npgsql 10.0.3, JwtBearer 10.0.15, Microsoft.Extensions.DependencyInjection.Abstractions 10.0.15 e Microsoft.NET.Test.Sdk 18.11.1 (versões com pelo menos duas semanas de publicação). `Dockerfile` e CI passaram para as imagens/SDK 10.0. A única mudança de código foi trocar `KnownNetworks` (obsoleto no .NET 10) por `KnownIPNetworks`. Resultado no .NET 10: build com **0 avisos e 0 erros**, nenhum pacote vulnerável, **142 de 142 testes xUnit** e **100 de 100 no teste de ponta a ponta** (runtime ASP.NET Core 10.0.12, banco recriado do zero). As linhas abaixo que citam o .NET 8 registram as execuções feitas antes da migração.

Ambiente: Windows 11; .NET SDK 10.0.401 (inicialmente compilando para `net8.0`, runtime .NET 8.0.14); Node.js 24.16.0. Execução em 26–28/11/2026. O banco foi testado em 28/11/2026, num **PostgreSQL 16.16** instalado localmente (Windows x64). O Docker Desktop está instalado, mas o engine não sobe nesta máquina: o log registra `virtualization-not-detected` e o WSL não está instalado.

### ✅ Executado, com resultado real

**Última rodada completa (29/11/2026: domínio OO, monitoramento e nome social).** Mesma máquina, PostgreSQL 16.16 local, .NET SDK 10.0.401, Node.js 24.16.0.

| Suíte | Resultado |
|---|---|
| Banco (`db/tests`, `executar_testes.ps1`, banco `oficina_teste` recriado) | **302 de 302 asserções, 9 de 9 arquivos** (nome social: 15 novas) |
| `dotnet build` | **0 avisos, 0 erros** |
| `dotnet test` (xUnit, .NET 10) | **289 de 289** (eram 176) |
| `dotnet list package --vulnerable --include-transitive` | nenhum pacote vulnerável nos 5 projetos |
| Painel (`web`, jsdom) | **55 de 55** (eram 48; 7 novos de nome social e linguagem neutra) |
| App (`mobile`, jsdom) | **28 de 28** (eram 25; 3 novos de nome social e saudação) |
| Ponta a ponta (banco `oficina_e2e` recriado do zero com `db/init/01..11`, API conectada como `oficina_api_e2e`) | **154 de 154** (eram 140; 14 novas de nome social) |
| Log JSON real da API do teste de ponta a ponta (854 linhas) | 0 ocorrências de senhas, PINs, tokens (`eyJ…`) ou hashes (`PBKDF2`); `CorrelationId` presente nos escopos |
| `/metrics` no sistema local | 200 direto na API (`127.0.0.1:5090`); **404 pelo servidor local na porta 8080**; métricas HTTP e de runtime com os nomes usados no dashboard |
| `X-Correlation-Id` no sistema local | ID enviado volta igual; sem cabeçalho, a API gera um (32 caracteres hex) |
| Parse de `docker-compose.yml`, `monitoramento/prometheus.yml`, provisionamento do Grafana (YAML) e do dashboard (JSON) | sintaxe válida |
| `11_nome_social.sql` no banco oficial `oficina` | aplicado em transação única, sem apagar nada (5 clientes, 3 usuários e 4 OS preservados) |
| Migração em banco existente (banco descartável com `01..10` + dados novos, depois o `11` **duas vezes**) | contagens iguais antes e depois (clientes 5, usuários 3, OS 2, pagamentos 1, ponto 1, auditoria 37); dados dos clientes idênticos (md5); 2ª aplicação sem erro (idempotente); colunas, CHECKs, índice, views, login e privilégios conferidos; `oficina_app` continua sem ler `senha_hash` |
| Roteiro dos fluxos pelo servidor local (porta 8091 → API 5091 → banco isolado) | **13 de 13 fluxos, 59 de 59 verificações**; log da API sem erros e sem segredos. Detalhe abaixo |
| Pacote `OficinaDigital-entrega.zip` extraído numa pasta vazia | build 0 avisos/0 erros; xUnit 289/289; painel 55/55 e app 28/28 (`npm ci` + `npm test`); banco 302/302. Ver [Pacote de entrega](#pacote-de-entrega) |

**Roteiro dos fluxos.** Ele percorre o caminho do navegador (servidor local → API → banco) com os três perfis, mas **é um script, não uma pessoa clicando**: a renderização das telas é coberta pelos testes jsdom, e ninguém usou o painel ou o app num navegador ou celular real nesta rodada.

| Fluxo | Resultado |
|---|---|
| 1. Abrir painel e app (páginas, PWA v1.3.0, CSP, bloqueio de `.env`/`package.json`/testes) | ✅ 9/9 |
| 2. Login nos 3 perfis, senha errada, nome para a saudação | ✅ 4/4 |
| 3. Clientes: cadastro com nome social, lista, edição, CPF repetido/inválido, nome social curto | ✅ 6/6 |
| 4. Veículos: cadastro, placa normalizada, placa inválida | ✅ 3/3 |
| 5. OS sem mecânico: indicador, fora do app, atribuição, aparece no app | ✅ 5/5 |
| 6. Serviços, peças e estoque (baixa, insuficiente, limite de quantidade, desconto) | ✅ 6/6 |
| 7. App: status e diagnóstico por `/api/sync`; mecânico não entrega | ✅ 3/3 |
| 8. Pagamento (Pix parcelado recusado, acima do saldo, crédito 3x) e entrega | ✅ 6/6 |
| 9. Ponto com PIN (PIN errado, app e painel) | ✅ 4/4 |
| 10. Equipe: cadastro com nome social, lista sem hash, login devolve o nome social, atendente barrado | ✅ 5/5 |
| 11. Controle de ponto (admin vê, atendente 403) | ✅ 2/2 |
| 12. Faturamento e relatórios (mecânico 403) | ✅ 3/3 |
| 13. `/metrics` bloqueado e `X-Correlation-Id` pelo proxy | ✅ 3/3 |

Na primeira execução, o fluxo 6 acusou 1 falha. **O erro era do roteiro, não do sistema**: ele pedia 99.999 peças, acima do limite de 10.000 por lançamento, e a API respondeu certo, com erro no campo `quantidade`. O roteiro passou a pedir "estoque + 1" (estoque insuficiente de verdade) e ganhou uma verificação do limite.

Histórico das rodadas anteriores:

| Item | Resultado |
|---|---|
| Todos os scripts `db/init/01..08` aplicados num banco novo | ok, sem erros |
| Suíte do banco (`db/tests`, via `executar_testes.ps1`) | **208 de 208 asserções aprovadas, 6 de 6 arquivos**, em 3 execuções seguidas: restrições 46, procedures 55, triggers 38, privilégios 46, views 14, desempenho 9. Com o controle de ponto (`06_ponto.sql`): **256 de 256, 7 de 7 arquivos** (ponto 48). Com o PIN (`07_pin_ponto.sql`): **287 de 287, 8 de 8 arquivos** (PIN 31). |
| `dotnet restore` com os **pacotes NuGet reais** (Npgsql 8.0.9, Microsoft.AspNetCore.Authentication.JwtBearer 8.0.34, xunit 2.9.3, xunit.runner.visualstudio 3.1.5, Microsoft.NET.Test.Sdk 17.14.1) | ok |
| `dotnet build -c Release` (solução completa) | **0 avisos, 0 erros**. A auditoria de vulnerabilidades do NuGet está como erro de build e passou |
| `dotnet list package --vulnerable --include-transitive` | nenhum pacote vulnerável |
| `dotnet test` (xUnit, runtime .NET 8.0.14) | **142 de 142 aprovados**; depois, no .NET 10 com o ponto: **161 de 161**; com o PIN: **176 de 176** |
| Smoke test da API **sem banco** | `/health` 200; `/health/ready` 503 (banco indisponível); cabeçalhos de segurança presentes e `Server` removido; 401 sem token e com token `alg=none`; 400 com erros por campo; 400 em português para campo desconhecido; login com banco fora → 503; **429 a partir da 9ª tentativa de login no minuto** |
| Testes do painel (jsdom 26.1.0) | **48 de 48 aprovados** (38 originais + 5 de "OS sem mecânico" + 5 do ponto, PIN e funcionários) |
| Testes do app do mecânico (jsdom 26.1.0) | **25 de 25 aprovados** (21 originais + 2 do UUID em contexto inseguro + 1 da atualização automática + 1 do ponto) |
| `npm audit` (web e mobile) | 0 vulnerabilidades |
| Parse de `.github/workflows/ci.yml` e `deploy/docker-compose.yml` com a biblioteca `yaml` | sintaxe válida |
| Ícones PNG | gerados por script e conferidos visualmente |

| **Teste de ponta a ponta** (`backend/tests/e2e/fluxo-completo.mjs`) | **100 de 100 verificações aprovadas.** API no **runtime ASP.NET Core 8.0.34** (instalado localmente pelo script oficial `dotnet-install`), conectada como `oficina_api` a um banco `oficina_e2e` recém-criado com `db/init`. No log da API: 0 respostas 500 e 0 linhas de erro. No .NET 10 com as melhorias de "OS sem mecânico": **104 de 104**. Com o controle de ponto: **127 de 127**. Última execução, com PIN e funcionários: **140 de 140**. |
| SQL do `99_papeis_login.sh` | Executado pelo `psql` com as mesmas variáveis. Criou `oficina_api` (membro de `oficina_app`, `statement_timeout=15s`) e `oficina_bi` (membro de `oficina_relatorio`, somente leitura), usados no teste de ponta a ponta. |

O primeiro smoke test (sem banco) rodou com `DOTNET_ROLL_FORWARD=Major` sobre o runtime ASP.NET Core 10.0.12. O teste de ponta a ponta, depois, rodou no runtime ASP.NET Core 8.0.34 de verdade.

Os testes encontraram e levaram à correção destes problemas:

1. O login do painel lia o campo por propriedade nomeada do formulário (`form.email`). Passou a usar `form.elements.namedItem`.
2. O 400 de corpo inválido saía com título genérico em inglês. Passou a ser tratado pelo manipulador de erros, em português.
3. **`db/init/04_triggers.sql`**: com desconto maior que o total da OS, o trigger `fn_os_total_cobre_pagamentos` disparava antes do CHECK `ck_os_desconto`, com a mensagem enganosa "ficaria menor que o valor já pago (R$ 0.00)". Agora ele ignora totais negativos e deixa o CHECK responder (23514, "O desconto não pode ser maior que o valor da OS").
4. **`db/init/03_tabelas.sql`**: com os índices separados `(status)` e `(mecanico_id, status)`, o PostgreSQL 16 escolhia `(status)` para "OS em aberto do mecânico" e filtrava ~3 mil linhas (~7 ms). Os dois foram trocados por um único **`ix_os_status_mecanico (status, mecanico_id)`**, que leva as duas condições ao índice (0,3–0,7 ms) e continua servindo os filtros só por status.
5. **`db/tests/90_desempenho_indices.sql`** (metodologia): a carga em massa deixava centenas de páginas na lista pendente dos índices GIN, o que quadruplicava o custo estimado e tornava o plano instável. O teste agora esvazia a lista (`gin_clean_pending_list`) antes de medir, como o autovacuum faria em produção.
6. **Executores dos testes**: num servidor em português as mensagens chegam como `NOTA:` em vez de `NOTICE:`. Os dois executores agora fixam `lc_messages=C`, e o `.ps1` é salvo com BOM para o PowerShell 5.1 ler os acentos.
7. **Editar usuário sempre falhava (500, `42501`)**, achado pelo teste de ponta a ponta. O `UPDATE` usava `senha_hash = coalesce(@hash, senha_hash)`, e ler a coluna exige `SELECT` nela, que o papel `oficina_app` não tem, de propósito. Resultado: nenhum usuário podia ser alterado, desativado ou ter a senha trocada pela API. Agora `senha_hash` só entra no `SET` quando há senha nova, e o teste cobre os dois caminhos.
8. **Log de erro poluído**: no ASP.NET Core 8, o `UseExceptionHandler` registra como erro, com stack trace, até as respostas esperadas (CPF duplicado, estoque insuficiente). Um middleware (`TraducaoErros`) agora traduz essas exceções antes, e elas entram no log como `info`; o `UseExceptionHandler` segue como última defesa.
9. **App do mecânico quebrava aberto por `http://IP` na rede**, achado ao preparar o teste no celular. A fila offline usava `crypto.randomUUID()`, que o navegador só oferece em contexto seguro (HTTPS ou `localhost`), então salvar qualquer alteração falharia. Agora a fila usa `crypto.getRandomValues()` quando necessário; dois testes novos simulam esse contexto (23 de 23 no app).

### Ganho medido dos índices (`EXPLAIN ANALYZE`)

PostgreSQL 16.16, Windows x64, máquina local. Massa gerada pelo teste, além do seed: 50.025 clientes, 20.010 peças e 30.000 OS (10 % em aberto, distribuídas entre 20 mecânicos). Cada valor é o **menor tempo de 5 execuções**; a faixa cobre as 3 execuções completas da suíte. "Sem índice" desliga `enable_indexscan`, `enable_bitmapscan` e `enable_indexonlyscan`, o que força Seq Scan.

| Consulta | Índice | Com índice | Sem índice (Seq Scan) | Ganho |
|---|---|---|---|---|
| `clientes.nome ILIKE '%vasconcellos%'` (25 resultados) | `ix_clientes_nome_trgm` (GIN pg_trgm) | 0,120 – 0,247 ms | 148,5 – 169,7 ms | 601× – 1.414× |
| `pecas.nome ILIKE '%turbocompressor%'` (10 resultados) | `ix_pecas_nome_trgm` (GIN pg_trgm) | 0,072 – 0,179 ms | 55,1 – 61,9 ms | 346× – 846× |
| OS em aberto de um mecânico (151 resultados) | `ix_os_status_mecanico` (B-tree) | 0,312 – 0,471 ms | 8,1 – 9,9 ms | 20,5× – 25,9× |

Os tempos absolutos dependem da máquina e do cache. O teste não exige um ganho mínimo: exige que o planner escolha o índice e que ele seja mais rápido que o Seq Scan.

### ❌ Não executado

| Item | Motivo e consequência |
|---|---|
| Executor bash `executar_testes.sh` | Não há bash na máquina; a suíte rodou pelo `executar_testes.ps1`, que aplica os mesmos arquivos na mesma ordem. O `.sh` recebeu os mesmos ajustes (`lc_messages`, `PGCLIENTENCODING`), mas não foi executado. |
| `db/init/99_papeis_login.sh` como script | O SQL dele foi executado (ver acima), mas o arquivo `.sh` em si só roda no entrypoint do container, que não subiu. |
| Painel e app em navegador e celular reais | O servidor local foi verificado por HTTP (23 de 23: páginas, tipos, cabeçalhos, bloqueios, repasse para a API e login real), mas nenhuma pessoa usou as telas num navegador ou celular ainda. |
| Docker | O engine do Docker Desktop não sobe nesta máquina (virtualização não detectada, WSL ausente). O `Dockerfile`, o `docker-compose.yml` (inclusive o perfil `monitoramento` com Prometheus e Grafana) e o `nginx.conf` **não foram construídos nem executados**; o bloqueio de `/metrics` foi verificado só no `servidor-local.mjs`, que replica a regra do nginx. Para destravar: ativar a virtualização na BIOS e rodar `wsl --install` como administrador. |
| GitHub Actions | O diretório não é um repositório Git e não há remoto; o workflow nunca rodou. |
| Deploy em nuvem | Não executado. Exige servidor, *secrets* (`DEPLOY_SSH_KEY`, `DEPLOY_KNOWN_HOSTS`, `DEPLOY_HOST`, `DEPLOY_USER`) e o environment `producao` com *required reviewers* configurado no GitHub. É isso que dá a etapa de aprovação. |
| Acessibilidade em navegador e leitor de tela reais | Só verificações estruturais em jsdom. Não houve teste com NVDA/TalkBack, axe ou Lighthouse, nem medição de contraste por ferramenta. |
| Instalação do PWA e service worker num navegador real | O `sw.js` foi testado em `vm` com APIs simuladas. |

---

## Pacote de entrega

`OficinaDigital-entrega.zip` traz a pasta `OficinaDigital/` com o código-fonte, os scripts do banco, os testes, o deploy e este README. Ele segue as regras do `.gitignore`:

- **ficam fora:** `.env` (e qualquer `.env.*`, exceto o `.env.example`), `node_modules/`, `bin/`, `obj/`, `TestResults/`, `.vscode/`, `*.log`, certificados e chaves (`*.pfx`, `*.key`);
- os nomes das entradas usam `/`, para extrair em Windows, Linux e macOS;
- nenhum arquivo do pacote contém senha, chave JWT ou dado pessoal: o `appsettings.json` tem `Chave` e `ConnectionStrings` vazios, e o `appsettings.Development.json` não tem senha.

Depois de extrair: `cp .env.example .env`, troque todas as senhas e siga [Como executar](#como-executar).

---

## Pendências e recomendações

1. **Docker**: ativar a virtualização na BIOS e rodar `wsl --install` como administrador, para construir a imagem e subir o compose com nginx, que ainda não foram executados.
2. **HTTPS** na borda (balanceador ou proxy), com o HSTS do `nginx.conf` ativado. Sem HTTPS, o PWA não instala fora de `localhost`.
3. **Backups** do PostgreSQL (`pg_dump` diário + WAL) e teste de restauração.
4. **LGPD**: o sistema guarda CPF, telefone e endereço. Defina a base legal, o prazo de retenção (inclusive da auditoria, que copia os dados) e o processo para atender pedidos de titulares.
5. O token fica no `localStorage`; a exposição a XSS é mitigada por `esc()` e pela CSP restritiva. Se o risco for considerado alto, migre para cookie `HttpOnly` + `SameSite=Strict` com proteção CSRF.
6. Fixar as *actions* do GitHub por SHA e rotacionar a `JWT_CHAVE` periodicamente (isso invalida todas as sessões).
