// =============================================================================
// Painel web — inicialização, login e roteamento por hash (#/rota?parametros).
// =============================================================================
import { criarApi } from './api.js';
import { aplicarPreferencias, ligarControles } from './acessibilidade.js';
import {
  telaPainel, telaClientes, telaVeiculos, telaPecas, telaOrdens, telaNovaOs, telaDetalheOs,
  telaPagamentos, telaFaturamento, telaMeuPonto, telaControlePonto, telaFuncionarios, tratarErro,
} from './telas.js';

const ROTAS_BALCAO = new Set(['clientes', 'veiculos', 'pecas', 'pagamentos', 'faturamento']);
const ROTAS_ADMIN = new Set(['controle-ponto', 'funcionarios']);

/** Interpreta "#/os/12?x=1" → { rota: 'os', segmentos: ['os','12'], params }. */
export function interpretarHash(hash) {
  const semPrefixo = String(hash ?? '').replace(/^#\/?/, '');
  const [caminho, consulta = ''] = semPrefixo.split('?');
  const segmentos = caminho.split('/').filter(Boolean).map((s) => decodeURIComponent(s));
  return { rota: segmentos[0] || 'painel', segmentos, params: new URLSearchParams(consulta) };
}

export function iniciar({ doc = document, janela = window, fetchFn } = {}) {
  const $ = (id) => doc.getElementById(id);
  const elAnuncio = $('anuncio');
  const elAlerta = $('alerta');
  const elAviso = $('aviso');
  let temporizadorAviso;

  function anunciar(msg) {
    // Limpar antes garante que mensagens repetidas sejam lidas de novo.
    elAnuncio.textContent = '';
    janela.setTimeout(() => { elAnuncio.textContent = msg; }, 50);
  }

  function avisar(msg, erro = false) {
    elAviso.textContent = msg;
    elAviso.classList.toggle('erro', erro);
    elAviso.hidden = false;
    if (erro) { elAlerta.textContent = msg; } else { anunciar(msg); }
    janela.clearTimeout(temporizadorAviso);
    temporizadorAviso = janela.setTimeout(() => { elAviso.hidden = true; elAlerta.textContent = ''; }, 6000);
  }

  const api = criarApi({
    fetchFn,
    armazenamento: janela.localStorage,
    aoNaoAutorizado: () => { mostrarLogin('Sua sessão expirou. Entre novamente.'); },
  });

  const tela = $('tela');
  const ctx = {
    api,
    tela,
    usuario: null,
    anunciar,
    avisar,
    navegar: (hash) => {
      if (janela.location.hash === hash) rotear();
      else janela.location.hash = hash;
    },
    titulo: (texto) => { doc.title = `${texto} — Oficina Digital`; },
  };

  function mostrarLogin(mensagem = '') {
    ctx.usuario = null;
    $('menu').hidden = true;
    $('sessao').hidden = true;
    tela.hidden = true;
    tela.innerHTML = '';
    $('tela-login').hidden = false;
    $('login-erro').textContent = mensagem;
    doc.title = 'Entrar — Oficina Digital';
    $('login-email').focus();
  }

  function mostrarAplicacao(usuario) {
    ctx.usuario = usuario;
    $('tela-login').hidden = true;
    tela.hidden = false;
    $('sessao').hidden = false;
    // usuario.nome já vem do login como nome de exibição (nome social, se houver).
    $('sessao-usuario').textContent = `Boas-vindas, ${usuario.nome} (${usuario.perfil})`;
    const menu = $('menu');
    menu.hidden = false;
    for (const li of menu.querySelectorAll('li[data-perfis]')) {
      li.hidden = !li.dataset.perfis.split(',').includes(usuario.perfil);
    }
  }

  function marcarMenu(rota) {
    for (const a of doc.querySelectorAll('#menu a[data-rota]')) {
      if (a.dataset.rota === rota) a.setAttribute('aria-current', 'page');
      else a.removeAttribute('aria-current');
    }
  }

  async function rotear() {
    if (!ctx.usuario) return;
    const { rota, segmentos, params } = interpretarHash(janela.location.hash);
    marcarMenu(rota);

    if ((ROTAS_BALCAO.has(rota) && ctx.usuario.perfil === 'mecanico')
        || (ROTAS_ADMIN.has(rota) && ctx.usuario.perfil !== 'admin')) {
      ctx.navegar('#/painel');
      return;
    }

    tela.setAttribute('aria-busy', 'true');
    try {
      switch (rota) {
        case 'painel': await telaPainel(ctx); break;
        case 'clientes': await telaClientes(ctx, params); break;
        case 'veiculos': await telaVeiculos(ctx, params); break;
        case 'pecas': await telaPecas(ctx, params); break;
        case 'pagamentos': await telaPagamentos(ctx, params); break;
        case 'faturamento': await telaFaturamento(ctx, params); break;
        case 'ponto': await telaMeuPonto(ctx); break;
        case 'controle-ponto': await telaControlePonto(ctx, params); break;
        case 'funcionarios': await telaFuncionarios(ctx); break;
        case 'os':
          if (segmentos[1] === 'nova') await telaNovaOs(ctx);
          else if (/^\d+$/.test(segmentos[1] ?? '')) await telaDetalheOs(ctx, segmentos[1]);
          else await telaOrdens(ctx, params);
          break;
        default:
          tela.innerHTML = '<h1 id="titulo-tela" tabindex="-1">Página não encontrada</h1><p><a href="#/painel">Voltar ao painel</a></p>';
      }
      // Leva o foco ao título da nova tela e anuncia a navegação.
      const titulo = doc.getElementById('titulo-tela');
      titulo?.focus();
      if (titulo) anunciar(`${titulo.textContent} carregado.`);
    } catch (e) {
      if (e?.status !== 401) {
        tela.innerHTML = '<h1 id="titulo-tela" tabindex="-1">Não foi possível carregar</h1><p class="mensagem-erro"></p>';
        tela.querySelector('.mensagem-erro').textContent = e?.message ?? 'Erro inesperado.';
        tratarErro(ctx, e);
      }
    } finally {
      tela.removeAttribute('aria-busy');
    }
  }

  $('form-login').addEventListener('submit', async (ev) => {
    ev.preventDefault();
    const form = ev.target;
    const botao = form.querySelector('button[type="submit"]');
    $('login-erro').textContent = '';
    botao.disabled = true;
    try {
      const campo = (nome) => form.elements.namedItem(nome);
      const usuario = await api.login(campo('email').value.trim(), campo('senha').value);
      form.reset();
      mostrarAplicacao(usuario);
      if (!janela.location.hash || janela.location.hash === '#') janela.location.hash = '#/painel';
      else await rotear();
    } catch (e) {
      $('login-erro').textContent = e?.message ?? 'Não foi possível entrar.';
      $('login-senha').focus();
    } finally {
      botao.disabled = false;
    }
  });

  $('btn-sair').addEventListener('click', () => {
    api.limparSessao();
    mostrarLogin('Você saiu do sistema.');
  });

  aplicarPreferencias(doc);
  ligarControles(doc, anunciar);
  janela.addEventListener('hashchange', rotear);

  const salvo = api.usuario();
  if (api.token() && salvo) {
    mostrarAplicacao(salvo);
    rotear();
  } else {
    mostrarLogin();
  }

  return { ctx, rotear };
}

// Inicia automaticamente no navegador (nos testes, iniciar() é chamado explicitamente).
if (typeof window !== 'undefined' && !window.__OFICINA_TESTE__) {
  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', () => iniciar());
  else iniciar();
}
