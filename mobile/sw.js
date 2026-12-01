// =============================================================================
// Service worker do app do mecânico.
//  * Pré-carrega o "shell" (HTML, CSS, JS, ícones) para abrir sem rede.
//  * NUNCA intercepta nem guarda respostas da API (/api/, /health): dados com
//    token e informações de clientes não ficam no Cache Storage. O próprio app
//    guarda o mínimo necessário e limpa ao sair.
//  * Navegação: rede primeiro, com o index.html em cache como reserva offline.
//  * Demais arquivos do shell: cache primeiro.
// =============================================================================
const VERSAO = 'mecanico-v1.3.0'; // troque a cada publicação para os aparelhos baixarem o app novo
const SHELL = [
  './',
  './index.html',
  './css/app.css',
  './js/app.js',
  './js/api.js',
  './js/fila.js',
  './js/util.js',
  './manifest.webmanifest',
  './icones/icone.svg',
  './icones/icone-192.png',
  './icones/icone-512.png',
];

self.addEventListener('install', (evento) => {
  evento.waitUntil(
    caches.open(VERSAO).then((cache) => cache.addAll(SHELL)).then(() => self.skipWaiting()),
  );
});

self.addEventListener('activate', (evento) => {
  evento.waitUntil(
    caches.keys()
      .then((chaves) => Promise.all(chaves.filter((c) => c !== VERSAO).map((c) => caches.delete(c))))
      .then(() => self.clients.claim()),
  );
});

function ignorar(requisicao) {
  if (requisicao.method !== 'GET') return true;
  const url = new URL(requisicao.url);
  if (url.origin !== self.location.origin) return true;
  return url.pathname.startsWith('/api/') || url.pathname.startsWith('/health');
}

self.addEventListener('fetch', (evento) => {
  const req = evento.request;
  if (ignorar(req)) return; // segue direto para a rede, sem cache

  if (req.mode === 'navigate') {
    evento.respondWith(
      fetch(req).catch(() => caches.match('./index.html', { ignoreSearch: true })),
    );
    return;
  }

  evento.respondWith(
    caches.match(req, { ignoreSearch: true }).then((emCache) => emCache || fetch(req)),
  );
});
