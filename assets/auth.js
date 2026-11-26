'use strict';
// MSAL owns authorization-code/PKCE processing. Only API access tokens are sent to
// our backend; it independently verifies signature and authorization claims.
window.EcpAuth=(()=>{
  let config=null,client=null,account=null,ready=false,interacting=false;
  const panel=()=>document.getElementById('auth-panel');
  function authFailure(prefix,error){
    const clean=value=>typeof value==='string'&&/^[A-Za-z0-9_.-]{1,100}$/.test(value)?value:'';
    const code=clean(error&&error.errorCode),sub=clean(error&&error.subError),reference=clean(error&&error.correlationId);
    const detail=[code,sub].filter(Boolean).join(' / ');
    console.warn('ECP Lite authentication failed',{code:code||'unknown',subError:sub,correlationId:reference});
    return prefix+(detail?' ('+detail+')':'')+(reference?' Reference: '+reference:'');
  }
  function message(text){document.getElementById('auth-message').textContent=text;}
  function application(visible){document.querySelector('main').hidden=!visible;document.querySelector('aside').hidden=!visible;panel().hidden=visible;}
  function requireSignIn(text){application(false);message(text||'Sign in with an account assigned to the ECP Lite application.');window.dispatchEvent(new CustomEvent('ecp-auth-required'));}
  async function start(){
    const response=await fetch('Api.ashx?action=auth-config',{cache:'no-store',credentials:'same-origin'});
    if(!response.ok)throw new Error('Authentication configuration could not be loaded.');
    config=await response.json();
    if(config.AuthenticationMode==='Windows'){application(true);return true;}
    document.getElementById('sign-in').hidden=false;
    document.getElementById('sign-in').disabled=true;
    if(!config.Configured){document.getElementById('sign-in').disabled=true;requireSignIn(config.Error||'Configure the Entra application before continuing.');return false;}
    if(typeof msal==='undefined'){requireSignIn('The local Microsoft MSAL library could not be loaded.');return false;}
    client=new msal.PublicClientApplication({auth:{clientId:config.ClientId,authority:config.Authority,redirectUri:config.RedirectUri,postLogoutRedirectUri:new URL('Default.aspx',location.href).href,navigateToLoginRequestUrl:true},cache:{cacheLocation:'sessionStorage'},system:{allowPlatformBroker:false,loggerOptions:{piiLoggingEnabled:false,loggerCallback:()=>{}}}});
    await client.initialize();
    const result=await client.handleRedirectPromise();
    ready=true;document.getElementById('sign-in').disabled=false;
    account=result&&result.account||client.getActiveAccount()||client.getAllAccounts()[0]||null;
    if(account){client.setActiveAccount(account);document.getElementById('sign-out').hidden=false;document.getElementById('sign-in').hidden=true;application(true);return true;}
    requireSignIn();return false;
  }
  async function headers(){
    if(!config||config.AuthenticationMode==='Windows')return {};
    if(!client||!account){requireSignIn();throw new Error('Entra sign-in is required.');}
    try{
      const result=await client.acquireTokenSilent({account,scopes:[config.Scope],cacheLookupPolicy:msal.CacheLookupPolicy.AccessTokenAndRefreshToken});
      return {Authorization:'Bearer '+result.accessToken};
    }catch(error){requireSignIn(authFailure('Your sign-in needs to be renewed. Sign in again to continue.',error));throw new Error('Entra sign-in needs renewal.');}
  }
  async function signIn(){
    if(!client||!ready||interacting)return;
    interacting=true;document.getElementById('sign-in').disabled=true;
    try{await client.loginRedirect({scopes:[config.Scope],prompt:'select_account'});}
    catch(error){message(authFailure('Microsoft sign-in could not be started.',error));}
    finally{interacting=false;document.getElementById('sign-in').disabled=false;}
  }
  async function signOut(){
    if(!client)return;
    const previous=account;account=null;requireSignIn('Signed out.');
    document.getElementById('sign-out').hidden=true;document.getElementById('sign-in').hidden=false;
    try{await client.logoutRedirect({account:previous,postLogoutRedirectUri:new URL('Default.aspx',location.href).href});}
    catch(error){message(authFailure('Microsoft sign-out could not be completed.',error));}
  }
  function denied(status,text){if(config&&config.AuthenticationMode==='Entra'&&(status===401||status===403)){document.getElementById('sign-in').hidden=false;requireSignIn(text);}}
  return {start,headers,signIn,signOut,denied,fail:error=>requireSignIn(authFailure('Microsoft sign-in initialization failed.',error))};
})();
document.addEventListener('DOMContentLoaded',()=>{
  document.getElementById('sign-in').addEventListener('click',()=>window.EcpAuth.signIn());
  document.getElementById('sign-out').addEventListener('click',()=>window.EcpAuth.signOut());
  if('serviceWorker' in navigator&&window.isSecureContext)navigator.serviceWorker.register('service-worker.js').catch(()=>{});
});
