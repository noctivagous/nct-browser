addEventListener('install', function (e) { e.waitUntil(Promise.resolve()); });
addEventListener('activate', function (e) { e.waitUntil(Promise.resolve()); });
onfetch = function (e) { if (e.request.url.indexOf('/smoke/data') >= 0) e.respondWith(new Response('sw-smoke-ok')); };
