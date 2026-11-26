'use strict';
const cacheName='ecp-lite-static-v063';
const publicFiles=['assets/app.css','assets/app.js','assets/auth.js','assets/vendor/msal-browser.min.js','assets/icon.svg','app.webmanifest','offline.html'];
const publicUrls=new Set(publicFiles.map(path=>new URL(path,self.registration.scope).href));
self.addEventListener('install',event=>{event.waitUntil(caches.open(cacheName).then(cache=>cache.addAll([...publicUrls])));self.skipWaiting();});
self.addEventListener('activate',event=>{event.waitUntil(caches.keys().then(keys=>Promise.all(keys.filter(key=>key.startsWith('ecp-lite-static-')&&key!==cacheName).map(key=>caches.delete(key)))).then(()=>self.clients.claim()));});
self.addEventListener('fetch',event=>{
  const request=event.request,url=new URL(request.url);
  if(request.method!=='GET'||url.origin!==self.location.origin)return;
  // API calls, OAuth redirect pages and all recipient responses stay network-only.
  if(publicUrls.has(url.href)){
    event.respondWith(fetch(request).then(response=>{if(response.ok){const copy=response.clone();caches.open(cacheName).then(cache=>cache.put(url.href,copy));}return response;}).catch(()=>caches.match(url.href)));return;
  }
  if(request.mode==='navigate'&&!url.pathname.endsWith('/auth-redirect.html'))event.respondWith(fetch(request).catch(()=>caches.match(new URL('offline.html',self.registration.scope).href)));
});
