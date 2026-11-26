'use strict';
const assert=require('node:assert/strict'),fs=require('node:fs'),vm=require('node:vm');
const elements=new Map(),warnings=[];let options,resolveInitialize,resolveLogin,loginCalls=0;
function element(id){if(!elements.has(id))elements.set(id,{hidden:false,disabled:false,textContent:'',addEventListener(){}});return elements.get(id);}
class Client {
 constructor(config){options=config;}
 initialize(){return new Promise(resolve=>{resolveInitialize=resolve;});}
 async handleRedirectPromise(){return null;}
 getActiveAccount(){return null;}
 getAllAccounts(){return [];}
 loginRedirect(){loginCalls++;return new Promise((resolve,reject)=>{resolveLogin={resolve,reject};});}
}
const context={window:{dispatchEvent(){}},document:{getElementById:element,querySelector:element,addEventListener(){}},console:{warn(...args){warnings.push(args);}},URL,location:{href:'https://ecp.example.test/Default.aspx'},CustomEvent:class{},msal:{PublicClientApplication:Client},fetch:async()=>({ok:true,json:async()=>({AuthenticationMode:'Entra',Configured:true,ClientId:'11111111-1111-1111-1111-111111111111',Authority:'https://login.microsoftonline.com/22222222-2222-2222-2222-222222222222',RedirectUri:'https://ecp.example.test/auth-redirect.html',Scope:'11111111-1111-1111-1111-111111111111/access_as_user'})})};
vm.createContext(context);vm.runInContext(fs.readFileSync(require('node:path').join(__dirname,'../assets/auth.js'),'utf8'),context);
(async()=>{
 const start=context.window.EcpAuth.start();await new Promise(setImmediate);
 assert.equal(options.cache.cacheLocation,'sessionStorage');assert.equal(options.cache.temporaryCacheLocation,undefined);
 assert.equal(element('sign-in').disabled,true);await context.window.EcpAuth.signIn();assert.equal(loginCalls,0);
 console.log('PASS: Redirect cache uses sessionStorage and sign-in waits for SDK initialization');
 resolveInitialize();await start;assert.equal(element('sign-in').disabled,false);
 const first=context.window.EcpAuth.signIn();await context.window.EcpAuth.signIn();assert.equal(loginCalls,1);
 console.log('PASS: Repeated clicks cannot start concurrent interactive requests');
 resolveLogin.reject({errorCode:'interaction_in_progress',subError:'test_suberror',correlationId:'44444444-4444-4444-4444-444444444444',message:'SECRET-TOKEN-DO-NOT-LOG',accessToken:'SECRET-TOKEN-DO-NOT-LOG'});await first;
 assert.match(element('auth-message').textContent,/interaction_in_progress/);assert.equal(element('sign-in').disabled,false);assert(!JSON.stringify(warnings).includes('SECRET-TOKEN'));assert(!element('auth-message').textContent.includes('SECRET-TOKEN'));
 console.log('PASS: Failure displays sanitized error/reference, reenables retry and never logs error objects/tokens');
 context.window.EcpAuth.fail({errorCode:'uninitialized_public_client_application',message:'SECRET-TOKEN'});
 assert.match(element('auth-message').textContent,/uninitialized_public_client_application/);
 console.log('PASS: Initialization errors retain their diagnostic code');
})().catch(error=>{console.error(error);process.exitCode=1;});
