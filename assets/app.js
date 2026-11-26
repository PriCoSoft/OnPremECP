'use strict';
const $ = id => document.getElementById(id);
const esc = value => String(value == null ? '' : value).replace(/[&<>"']/g, ch => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[ch]));
const html = (id, value) => { $(id).innerHTML = value; };
const initials = name => String(name || '?').split(' ').slice(0,2).map(p=>p[0]).join('').toUpperCase();
const typeName = type => type === 'Shared' ? 'Shared mailbox' : 'User mailbox';
const state = {recipients:[],filter:'all',page:1,size:25,pages:1,total:0,rowId:null,selected:null,nextType:null,provision:false,activity:[],token:'',writable:false,dirty:false,busy:false,reviewed:'',listSequence:0,openSequence:0,candidateSequence:0,candidates:[],candidateId:null,candidatePage:1,candidatePages:1};
let opener=null, searchTimer, candidateTimer;
const columnStorageKey='ecp-lite-columns-v2';
state.profileFields=[];state.columns=[];
state.columnWidthsManual=false;state.sort='name';state.direction='asc';
let columnDrag=null;
function columnDefinitions() {
  const base=[
    {key:'name',label:'DisplayName',width:260,min:150,visible:true},
    {key:'email',label:'E-mail address',width:300,min:150,visible:true},
    {key:'type',label:'Type',width:170,min:120,visible:true},
    {key:'gal',label:'GAL visible',width:110,min:100,visible:true},
    {key:'upn',label:'User principal name',width:270,min:160,visible:false}
  ];
  return base.concat(state.profileFields.filter(f=>f.Attribute!=='displayName').map(f=>({key:'profile-'+f.Attribute,label:f.Label,width:180,min:100,visible:false,attribute:f.Attribute})));
}
function configureColumns() {
  const definitions=columnDefinitions();let saved=state.columns;
  if(!saved.length){try{const stored=JSON.parse(localStorage.getItem(columnStorageKey)||'{}');saved=stored.columns||[];state.columnWidthsManual=stored.manualWidths===true;}catch(_){saved=[];}}
  if(!Array.isArray(saved))saved=[];
  const seen=new Set(),columns=[];
  for(const item of saved){
    const definition=item&&definitions.find(c=>c.key===item.key);if(!definition||seen.has(item.key))continue;
    seen.add(item.key);const width=Number(item.width);
    columns.push({...definition,visible:definition.key==='name'||item.visible===true,width:Number.isFinite(width)?Math.max(definition.min,Math.min(900,Math.round(width))):definition.width});
  }
  state.columns=columns.concat(definitions.filter(c=>!seen.has(c.key)));
}
function saveColumns(){try{localStorage.setItem(columnStorageKey,JSON.stringify({manualWidths:state.columnWidthsManual,columns:state.columns.map(({key,width,visible})=>({key,width,visible}))}));}catch(_){/* Browser storage is optional. */}}
function visibleColumns(){return state.columns.filter(c=>c.visible);}
function cellContent(r,column){
  if(column.key==='name')return '<div class="person"><input type="radio" name="selected-recipient" value="'+r.Id+'" aria-label="Select '+esc(r.Name)+'" '+(r.Id===state.rowId?'checked':'')+'><span class="avatar">'+esc(initials(r.Name))+'</span><div class="name-content"><button class="recipient-name" data-open="'+r.Id+'" title="'+esc(r.Name)+'">'+esc(r.Name)+'</button><small>'+esc(r.Account)+'</small></div></div>';
  if(column.key==='type')return '<span class="type-pill">'+typeName(r.MailboxType)+'</span><small class="mailbox-location">'+(r.Remote?'Remote':'On-premises')+'</small>';
  if(column.key==='gal')return '<span class="visibility '+(r.Hidden?'hidden':'')+'">'+(r.Hidden?'No':'Yes')+'</span>';
  return esc((column.key==='email'?r.Primary:column.key==='upn'?r.Upn:(r.Profile||{})[column.attribute])||'—');
}
function renderRecipientTable(){
  const columns=visibleColumns();
  html('recipient-colgroup',columns.map(c=>'<col data-column="'+c.key+'">').join(''));
  html('recipient-headers',columns.map(c=>'<th scope="col" data-column="'+c.key+'" aria-sort="'+(state.sort===c.key?(state.direction==='asc'?'ascending':'descending'):'none')+'"><button class="column-sort" data-sort="'+c.key+'" aria-label="Sort by '+esc(c.label)+'"><span class="column-label">'+esc(c.label)+'</span><span class="sort-indicator" aria-hidden="true">'+(state.sort===c.key?(state.direction==='asc'?'↑':'↓'):'↕')+'</span></button><span class="column-resizer" role="separator" aria-orientation="vertical" tabindex="0" data-resize="'+c.key+'" aria-label="Resize '+esc(c.label)+' column" aria-valuemin="'+c.min+'" aria-valuemax="900" aria-valuenow="'+c.width+'" title="Drag to resize; use arrow keys when focused"></span></th>').join(''));
  html('recipient-rows',state.recipients.length?state.recipients.map(r=>'<tr data-id="'+r.Id+'" class="'+(r.Id===state.rowId?'selected-row':'')+'">'+columns.map(c=>'<td data-column="'+c.key+'" class="'+(c.key==='email'?'email-cell':'')+'"'+(c.key==='name'||c.key==='type'||c.key==='gal'?'':' title="'+esc((c.key==='email'?r.Primary:c.key==='upn'?r.Upn:(r.Profile||{})[c.attribute])||'')+'"')+'>'+cellContent(r,c)+'</td>').join('')+'</tr>').join(''):'<tr><td colspan="'+columns.length+'" class="empty">No user or shared mailboxes match your search.</td></tr>');
  applyColumnSizing();
}
function applyColumnSizing(){
  const columns=visibleColumns();if(!columns.length)return;
  const available=document.querySelector('.table-scroll').clientWidth,total=columns.reduce((sum,c)=>sum+c.width,0),minimum=columns.reduce((sum,c)=>sum+c.min,0);
  let widths=columns.map(c=>c.width);
  if(!state.columnWidthsManual||total<available){
    const target=Math.max(available,minimum),extra=target-minimum;let remaining=target;
    widths=columns.map((c,index)=>{const width=index===columns.length-1?remaining:c.min+Math.floor(extra*c.width/total);remaining-=width;return width;});
  }
  $('recipient-table').style.width=widths.reduce((sum,width)=>sum+width,0)+'px';
  columns.forEach((c,index)=>{
    c.renderWidth=widths[index];const col=$('recipient-colgroup').querySelector('[data-column="'+c.key+'"]');if(col)col.style.width=widths[index]+'px';
    const handle=$('recipient-headers').querySelector('[data-resize="'+c.key+'"]');if(handle)handle.setAttribute('aria-valuenow',widths[index]);
  });
}
function resizeSnapshot(column){
  const columns=visibleColumns();columns.forEach(c=>c.width=c.renderWidth||c.width);state.columnWidthsManual=true;
  const index=columns.indexOf(column),neighbor=columns[index+1]||columns[index-1];
  return {column,neighbor,startWidth:column.width,neighborWidth:neighbor?neighbor.width:0};
}
function resizeFromSnapshot(snapshot,width){
  const {column,neighbor,startWidth,neighborWidth}=snapshot;
  column.width=Math.max(column.min,Math.min(900,Math.round(width)));
  if(neighbor)neighbor.width=Math.max(neighbor.min,Math.min(900,neighborWidth-(column.width-startWidth)));
  applyColumnSizing();
}
function renderColumnOptions(){
  html('column-options',state.columns.map((c,index)=>'<div class="column-option"><label><input type="checkbox" data-column-visible="'+c.key+'" '+(c.visible?'checked ':'')+(c.key==='name'?'disabled ':'')+'>'+esc(c.label)+'</label><button class="column-move" data-move="'+c.key+'" data-direction="-1" aria-label="Move '+esc(c.label)+' left" '+(index===0?'disabled':'')+'>←</button><button class="column-move" data-move="'+c.key+'" data-direction="1" aria-label="Move '+esc(c.label)+' right" '+(index===state.columns.length-1?'disabled':'')+'>→</button></div>').join(''));
}
function closeColumnOptions(){ $('columns-menu').hidden=true;$('columns-button').setAttribute('aria-expanded','false'); }
function placeColumnOptions(){
  if($('columns-menu').hidden)return;
  const toolbar=document.querySelector('.toolbar-sticky').getBoundingClientRect(),below=window.innerHeight-toolbar.bottom-12,above=toolbar.top-76;
  const upward=below<180&&above>below,menu=$('columns-menu');
  menu.style.top=upward?'auto':'calc(100% + 6px)';menu.style.bottom=upward?'calc(100% + 6px)':'auto';
  menu.style.maxHeight=Math.max(100,Math.floor(upward?above:below))+'px';
}
function renderProfile(r){
  const groups=new Map();
  for(const field of state.profileFields){if(!groups.has(field.Group))groups.set(field.Group,[]);groups.get(field.Group).push(field);}
  html('profile-fields',Array.from(groups,([group,fields])=>'<section class="profile-group"><h3>'+esc(group)+'</h3>'+fields.map(f=>'<label>'+esc(f.Label)+(f.Input==='textarea'?'<textarea rows="3" data-profile="'+f.Attribute+'" maxlength="'+f.MaxLength+'">'+esc((r.Profile||{})[f.Attribute]||'')+'</textarea>':'<input type="'+f.Input+'" data-profile="'+f.Attribute+'" maxlength="'+f.MaxLength+'" value="'+esc((r.Profile||{})[f.Attribute]||'')+'">')+'<small>'+esc(f.Attribute)+'</small></label>').join('')+'</section>').join(''));
  $('profile-tab').hidden=state.profileFields.length===0;
}
async function api(action, payload, query={}) {
  const args=new URLSearchParams({action,...query});
  const authHeaders=await window.EcpAuth.headers();
  const options=payload?{method:'POST',headers:{...authHeaders,'Content-Type':'application/json','X-CSRF-Token':state.token},body:JSON.stringify(payload)}:{cache:'no-store',headers:authHeaders};
  const response=await fetch('Api.ashx?'+args,options);
  let data; try { data=await response.json(); } catch (_) { throw new Error('The server returned an unexpected response. Check the IIS configuration.'); }
  if(!response.ok){window.EcpAuth.denied(response.status,data.Error||'Access was denied.');throw new Error(data.Error || 'Request failed.');}
  return data;
}
function notice(message,error=false) { $('notice').hidden=false; $('notice').className=error?'error':''; $('notice').textContent=message; }
function settings(data) {
  const rows=[['Mode',data.Mode],['AD domain',data.Domain||'Automatic: computer AD domain'],['Transport',data.Transport+' / TCP '+data.Port+(data.Transport==='LDAPS'?' · certificate validation '+(data.CertificateVerification?'enabled':'disabled'):' · Windows signing and sealing')],['Server',data.Server],['Directory scope',data.Scope],['Tenant routing domain',data.RoutingDomain||'(not configured)'],['Write access',data.Writable?(data.Mode==='Demo'?'Demo only':'Enabled'):'Read only'],['Authorized user',data.Identity]];
  html('settings-content','<h2>Directory connection</h2>'+rows.map(([k,v])=>'<div class="setting-row"><span>'+esc(k)+'</span><strong>'+esc(v)+'</strong></div>').join('')+'<div class="connection-test"><button type="button" class="button primary" id="test-connection">Test directory connection</button><p>Reads directory connection information under the server process identity. No recipient attributes are changed.</p><div id="connection-result" role="status"></div></div>');
  $('test-connection').addEventListener('click',testConnection);
}
async function load() {
  const sequence=++state.listSequence;
  $('refresh').disabled=true; $('previous-page').disabled=true; $('next-page').disabled=true; $('recipient-rows').setAttribute('aria-busy','true');
  try {
    const data=await api('list',null,{type:state.filter,q:$('search').value.trim(),page:state.page,pageSize:state.size,sort:state.sort,direction:state.direction});
    if(sequence!==state.listSequence)return;
    Object.assign(state,{recipients:data.Recipients,token:data.Token,writable:data.Writable,mode:data.Mode,routing:data.RoutingDomain,scope:data.Scope,page:data.Page,size:data.PageSize,pages:data.TotalPages,total:data.Total,rowId:null,profileFields:data.ProfileFields||[]});
    configureColumns();
    $('mode').textContent=data.Mode; $('identity').textContent=data.Identity;
    $('connection').textContent=data.Mode==='Demo'?'Demo directory ready':'Active Directory connected';
    $('demo-banner').hidden=data.Mode!=='Demo';
    $('total').textContent=data.Stats.Total; $('user-count').textContent=data.Stats.Users; $('shared-count').textContent=data.Stats.Shared;
    settings(data); render();
    // Connection state is available in setup and action availability.
  } catch(error) {
    if(sequence!==state.listSequence)return;
    notice(error.message,true); $('connection').textContent='Connection unavailable'; state.recipients=[]; state.rowId=null; updateActions();
    html('recipient-rows','<tr><td colspan="'+Math.max(1,visibleColumns().length)+'" class="empty">Unable to load recipients. See the message above.</td></tr>');
  } finally { if(sequence===state.listSequence){$('refresh').disabled=false;$('recipient-rows').setAttribute('aria-busy','false');} }
}
function updateActions() {
  const r=state.recipients.find(row=>row.Id===state.rowId);
  $('open-details').disabled=!r;
  $('convert-recipient').disabled=!r||!r.CanConvert||!state.writable;
  const conversionLabel=r?(r.MailboxType==='Shared'?'Convert to user mailbox':'Convert to shared mailbox'):'Convert mailbox type';
  $('convert-recipient').querySelector('.tool-label').textContent=conversionLabel;
  $('convert-recipient').setAttribute('aria-label',conversionLabel);
  $('convert-recipient').title=!state.writable?'This connection is read-only':r&&!r.CanConvert?'This mailbox state requires Exchange management tools':'';
}
function render() {
  $('result-count').textContent=state.total+' recipients';
  $('scope-label').textContent='Directory scope: '+state.scope;
  renderRecipientTable();
  $('range-label').textContent=state.total?((state.page-1)*state.size+1)+'–'+Math.min(state.page*state.size,state.total)+' of '+state.total:'0 recipients';
  $('page-number').value=state.page; $('page-number').max=state.pages; $('page-total').textContent='of '+state.pages;
  $('previous-page').disabled=state.page<=1; $('next-page').disabled=state.page>=state.pages;
  updateActions();
}
function pane(name) {
  ['general','profile','addresses','custom','extended'].forEach(p=>$(p+'-pane').hidden=p!==name);
  document.querySelectorAll('[data-pane]').forEach(b=>b.classList.toggle('active',b.dataset.pane===name));
}
let lockedScrollY=0;
function lockPageScroll(locked){
  if(locked&&!document.body.classList.contains('dialog-open')){
    lockedScrollY=window.scrollY;
    document.body.style.top=-lockedScrollY+'px';
    document.body.classList.add('dialog-open');
  }else if(!locked&&document.body.classList.contains('dialog-open')){
    document.body.classList.remove('dialog-open');document.body.style.top='';
    window.scrollTo(0,lockedScrollY);
  }
}
function showOverlay() { lockPageScroll(true);closeColumnOptions();$('overlay').hidden=false; document.querySelector('main').inert=true; document.querySelector('aside').inert=true; }
function hideOverlay() { lockPageScroll(false); $('overlay').hidden=true; document.querySelector('main').inert=false; document.querySelector('aside').inert=false; }
function updateEditorType() {
  $('editor-type').textContent=typeName(state.nextType)+(state.provision?' · new remote recipient':state.nextType!==state.selected.MailboxType?' · pending':'');
  $('editor-convert').hidden=state.provision;
  $('editor-convert').textContent=state.selected.MailboxType==='Shared'?'Convert to user mailbox':'Convert to shared mailbox';
  $('editor-convert').disabled=!state.writable||!state.selected.CanConvert||state.nextType!==state.selected.MailboxType;
}
async function openEditor(id,options={}) {
  const sequence=++state.openSequence;
  try {
    const data=await api(options.provision?'candidate':'get',null,{id});
    if(sequence!==state.openSequence)return;
    const r=data.Recipient;
    opener=document.activeElement;
    Object.assign(state,{selected:r,dirty:false,reviewed:'',provision:!!options.provision,nextType:options.type||r.MailboxType});
    $('editor-title').textContent=r.Name; $('editor-upn').textContent=r.Upn||r.Account; $('editor-avatar').textContent=initials(r.Name);
    $('upn').value=r.Upn||''; $('alias').value=r.Alias||r.Account; $('primary').value=r.Primary||r.Upn||'';
    $('target').value=(r.Target||'').replace(/^smtp:/i,'');
    if(state.provision&&!$('target').value&&state.routing)$('target').value=$('alias').value+'@'+state.routing;
    $('hidden').checked=r.Hidden; $('authenticated').checked=r.Authenticated;
    $('proxies').value=r.Proxies.filter(p=>!p.startsWith('SMTP:')).join('\n');
    $('provision-box').hidden=!state.provision;
    $('provision-description').textContent='This user will be marked as a remote '+(state.nextType==='Shared'?'shared':'user')+' mailbox after review.';
    const attrs=[['distinguishedName',r.Dn],['sAMAccountName',r.Account],['mailNickname',r.Alias],['mail',r.Primary],['targetAddress',r.Target],['msExchRemoteRecipientType',r.RemoteType],['msExchRecipientTypeDetails',r.TypeDetails],['msExchRecipientDisplayType',r.DisplayType],['uSNChanged / version',r.Version]];
    html('readonly-attributes',attrs.map(([k,v])=>'<div class="attribute-row"><span>'+esc(k)+'</span><code>'+esc(v||'(not set)')+'</code></div>').join(''));
    html('custom-attributes',r.Custom.map((v,i)=>'<label>Custom attribute '+(i+1)+'<input data-custom="'+i+'" value="'+esc(v)+'" maxlength="1024"><small>extensionAttribute'+(i+1)+'</small></label>').join(''));
    renderProfile(r);
    $('editor-form').querySelectorAll('input,textarea').forEach(input=>input.disabled=!state.writable);
    $('review').hidden=true; $('editor-error').hidden=true; $('save').textContent='Review changes'; $('save').disabled=!state.writable;
    $('save-hint').textContent=state.writable?'Review before applying':'Read-only connection';
    $('add-dialog').hidden=true; $('editor').hidden=false; showOverlay(); pane('general'); updateEditorType(); $('close-editor').focus();
    if(options.convert&&state.writable&&r.CanConvert) stageConversion();
  } catch(error) { if(!$('add-dialog').hidden){$('add-error').hidden=false;$('add-error').textContent=error.message;}else notice(error.message,true); }
}
function closeEditor() {
  if(state.busy)return;
  if(state.dirty&&!window.confirm('Discard your unsaved changes?'))return;
  ++state.openSequence; $('editor').hidden=true; hideOverlay(); state.selected=null; state.dirty=false;
  if(opener&&opener.isConnected&&!opener.closest('[hidden]'))opener.focus();
}
function invalidate() { state.dirty=true; state.reviewed=''; $('review').hidden=true; $('save').textContent='Review changes'; $('save-hint').textContent='Unsaved changes'; $('editor-error').hidden=true; }
function stageConversion() {
  if(!state.selected||!state.selected.CanConvert||!state.writable)return;
  state.nextType=state.selected.MailboxType==='Shared'?'Regular':'Shared'; invalidate(); updateEditorType(); $('editor-form').requestSubmit();
}
function payload() {
  return {Id:state.selected.Id,Version:state.selected.Version,MailboxType:state.nextType,Upn:$('upn').value,Alias:$('alias').value,Primary:$('primary').value,Target:$('target').value,Hidden:$('hidden').checked,Authenticated:$('authenticated').checked,Provision:state.provision,Profile:Object.fromEntries(Array.from(document.querySelectorAll('[data-profile]')).map(input=>[input.dataset.profile,input.value])),Proxies:$('proxies').value.split(/\r?\n/).map(p=>p.trim()).filter(Boolean),Custom:Array.from(document.querySelectorAll('[data-custom]')).map(input=>input.value)};
}
$('editor-form').addEventListener('input',invalidate);
$('editor-form').addEventListener('submit',async event=>{
  event.preventDefault(); if(state.busy||!state.writable)return;
  const body=payload(), serialized=JSON.stringify(body), committing=state.reviewed===serialized;
  state.busy=true; $('save').disabled=true; $('save').textContent=committing?'Applying…':'Validating…'; $('editor-error').hidden=true;
  try {
    const data=await api(committing?'save':'preview',body);
    if(!committing) {
      if(!data.Changes.length){$('save-hint').textContent='No changes to apply';state.dirty=false;state.reviewed='';$('save').textContent='Review changes';return;}
      html('diff',data.Changes.map(c=>'<div class="diff-row"><strong>'+esc(c.Attribute)+'</strong><pre class="before">− '+esc(c.Before||'(not set)')+'</pre><pre class="after">+ '+esc(c.After||'(not set)')+'</pre></div>').join(''));
      if(data.CloudCommand)html('diff',$('diff').innerHTML+'<div class="cloud-step"><strong>Exchange Online follow-up</strong><p>For a migrated mailbox, also run this in an authenticated Exchange Online PowerShell session. This app does not execute it. Verify cloud type and licensing separately.</p><pre>'+esc(data.CloudCommand)+'</pre></div>');
      $('review').hidden=false;state.reviewed=serialized;$('save').textContent=state.mode==='Demo'?'Apply demo changes':'Apply to Active Directory';$('save-hint').textContent=data.Changes.length+' attribute changes';$('review').scrollIntoView({behavior:'smooth',block:'start'});
    } else {
      state.activity.unshift({time:new Date().toLocaleString(),name:state.selected.Name,result:state.mode==='Demo'?'Demo changes saved':'AD changes committed'});
      html('activity-rows',state.activity.map(a=>'<tr><td>'+esc(a.time)+'</td><td>'+esc(a.name)+'</td><td>'+esc(a.result)+'</td></tr>').join(''));
      state.dirty=false;state.busy=false;closeEditor(); await load();
      notice((state.mode==='Demo'?'Demo changes saved. Active Directory was not changed.':'Changes committed to Active Directory. Allow time for directory synchronization.')+(data.CloudCommand?' Exchange Online follow-up for migrated mailboxes: '+data.CloudCommand:''));
    }
  } catch(error){$('editor-error').textContent=error.message;$('editor-error').hidden=false;$('editor-error').scrollIntoView({block:'nearest'});state.reviewed='';$('save').textContent='Review changes';}
  finally{state.busy=false;$('save').disabled=!state.writable;}
});
function openAdd() {
  opener=document.activeElement; state.candidateId=null;state.candidates=[];state.candidatePage=1;state.candidatePages=1;++state.candidateSequence;
  $('candidate-search').value='';html('candidate-results','');$('candidate-message').textContent='Enter at least three characters to search.';
  $('candidate-range').textContent='';$('candidate-previous').disabled=true;$('candidate-next').disabled=true;$('add-continue').disabled=true;$('add-error').hidden=true;
  $('add-hint').textContent=state.writable?'Existing AD users only':'Read-only preview';
  document.querySelector('input[name="add-type"][value="Regular"]').checked=true;
  $('add-dialog').hidden=false;showOverlay();$('candidate-search').focus();
}
function closeAdd(){++state.candidateSequence;clearTimeout(candidateTimer);$('add-dialog').hidden=true;hideOverlay();if(opener&&opener.isConnected)opener.focus();}
async function searchCandidates(reset=true) {
  const query=$('candidate-search').value.trim(), sequence=++state.candidateSequence;
  if(reset)state.candidatePage=1;
  state.candidateId=null;$('add-continue').disabled=true;$('add-error').hidden=true;
  if(query.length<3){html('candidate-results','');$('candidate-message').textContent='Enter at least three characters to search.';$('candidate-range').textContent='';$('candidate-previous').disabled=true;$('candidate-next').disabled=true;return;}
  $('candidate-message').textContent='Searching Active Directory…';$('candidate-previous').disabled=true;$('candidate-next').disabled=true;
  try {
    const data=await api('candidates',null,{q:query,page:state.candidatePage,pageSize:10});
    if(sequence!==state.candidateSequence)return;
    state.candidates=data.Recipients;state.candidatePage=data.Page;state.candidatePages=data.TotalPages;
    $('candidate-message').textContent=data.Total?data.Total+' eligible AD users found':'No eligible AD users found.';
    html('candidate-results',data.Recipients.map(r=>'<label class="candidate-row"><input type="radio" name="candidate" value="'+r.Id+'"><span class="avatar">'+esc(initials(r.Name))+'</span><span><strong>'+esc(r.Name)+'</strong><small>'+esc(r.Upn||r.Account)+'</small></span></label>').join(''));
    $('candidate-range').textContent='Page '+data.Page+' of '+data.TotalPages;$('candidate-previous').disabled=data.Page<=1;$('candidate-next').disabled=data.Page>=data.TotalPages;
  }catch(error){if(sequence===state.candidateSequence){$('candidate-message').textContent=error.message;html('candidate-results','');}}
}
async function testConnection() {
  const sequence=state.listSequence,button=$('test-connection');button.disabled=true;$('connection-result').textContent='Discovering domain controller and checking directory access…';
  try {
    const data=await api('connection');
    if(sequence!==state.listSequence)return;
    html('connection-result','<div class="'+(data.Connected?'connection-success':'error')+'"><strong>'+esc(data.Connected?'Directory connection successful':'Connection requires attention')+'</strong><p>'+esc(data.Message)+'</p></div>'+[['Domain',data.Domain],['Domain source',data.DomainSource],['Domain controller',data.Server],['Transport',data.Transport+' / '+data.Port],['Directory scope',data.Scope||'(not resolved)'],['Process identity',data.ProcessIdentity],['Web identity',data.WebIdentity]].filter(([,v])=>v).map(([k,v])=>'<div class="setting-row"><span>'+esc(k)+'</span><strong>'+esc(v)+'</strong></div>').join(''));
  }catch(error){if(sequence===state.listSequence&&$('connection-result'))$('connection-result').textContent=error.message;}finally{button.disabled=false;}
}
$('recipient-rows').addEventListener('click',event=>{
  const row=event.target.closest('tr[data-id]');if(!row)return;
  state.rowId=row.dataset.id;updateActions();
  document.querySelectorAll('#recipient-rows tr[data-id]').forEach(tr=>{tr.classList.toggle('selected-row',tr.dataset.id===state.rowId);tr.querySelector('input[type="radio"]').checked=tr.dataset.id===state.rowId;});
  if(event.target.closest('[data-open]'))openEditor(state.rowId);
});
$('recipient-rows').addEventListener('dblclick',event=>{const row=event.target.closest('tr[data-id]');if(row&&!event.target.closest('[data-open]'))openEditor(row.dataset.id);});
$('open-details').addEventListener('click',()=>openEditor(state.rowId));
$('convert-recipient').addEventListener('click',()=>openEditor(state.rowId,{convert:true}));
$('editor-convert').addEventListener('click',stageConversion);
$('add-recipient').addEventListener('click',openAdd);
$('candidate-form').addEventListener('submit',event=>{event.preventDefault();clearTimeout(candidateTimer);searchCandidates();});
$('candidate-search').addEventListener('input',()=>{++state.candidateSequence;state.candidateId=null;$('add-continue').disabled=true;clearTimeout(candidateTimer);candidateTimer=setTimeout(()=>searchCandidates(),350);});
$('candidate-results').addEventListener('change',event=>{if(event.target.name==='candidate'){state.candidateId=event.target.value;$('add-continue').disabled=false;}});
$('add-continue').addEventListener('click',()=>{if(state.candidateId)openEditor(state.candidateId,{provision:true,type:document.querySelector('input[name="add-type"]:checked').value});});
$('candidate-previous').addEventListener('click',()=>{state.candidatePage--;searchCandidates(false);});
$('candidate-next').addEventListener('click',()=>{state.candidatePage++;searchCandidates(false);});
['close-add','cancel-add'].forEach(id=>$(id).addEventListener('click',closeAdd));
$('search').addEventListener('input',()=>{clearTimeout(searchTimer);searchTimer=setTimeout(()=>{state.page=1;load();},350);});
$('refresh').addEventListener('click',()=>{clearTimeout(searchTimer);$('notice').hidden=true;load();});
$('previous-page').addEventListener('click',()=>{state.page--;load();});$('next-page').addEventListener('click',()=>{state.page++;load();});
$('page-size').addEventListener('change',()=>{state.size=Number($('page-size').value);state.page=1;load();});
function goPage(){state.page=Math.max(1,Math.min(state.pages,Number($('page-number').value)||1));load();}
$('go-page').addEventListener('click',goPage);
$('page-number').addEventListener('keydown',event=>{if(event.key==='Enter'){event.preventDefault();goPage();}});
['cancel','close-editor'].forEach(id=>$(id).addEventListener('click',closeEditor));
$('overlay').addEventListener('click',()=>!$('add-dialog').hidden?closeAdd():closeEditor());
 document.querySelectorAll('[data-filter]').forEach(button=>button.addEventListener('click',()=>{clearTimeout(searchTimer);state.filter=button.dataset.filter;state.page=1;document.querySelectorAll('[data-filter]').forEach(b=>b.classList.toggle('active',b===button));load();}));
document.querySelectorAll('[data-pane]').forEach(button=>button.addEventListener('click',()=>pane(button.dataset.pane)));
document.querySelectorAll('[data-view]').forEach(button=>button.addEventListener('click',()=>{document.querySelectorAll('[data-view]').forEach(b=>b.classList.toggle('active',b===button));['recipients','activity','settings'].forEach(v=>$(v+'-view').hidden=v!==button.dataset.view);if(button.dataset.view==='activity'&&!state.activity.length)html('activity-rows','<tr><td colspan="3" class="empty">No changes yet in this browser session.</td></tr>');}));
document.addEventListener('keydown',event=>{
  const dialog=!$('add-dialog').hidden?$('add-dialog'):!$('editor').hidden?$('editor'):null;if(!dialog)return;
  if(event.key==='Escape'){dialog.id==='add-dialog'?closeAdd():closeEditor();return;}
  if(event.key==='Tab'){const items=Array.from(dialog.querySelectorAll('button,input,textarea,select')).filter(e=>!e.disabled&&e.getClientRects().length),first=items[0],last=items[items.length-1];if(event.shiftKey&&document.activeElement===first){event.preventDefault();last.focus();}else if(!event.shiftKey&&document.activeElement===last){event.preventDefault();first.focus();}}
});
window.addEventListener('beforeunload',event=>{if(state.dirty){event.preventDefault();event.returnValue='';}});
$('columns-button').addEventListener('click',()=>{
  const opening=$('columns-menu').hidden;
  if(!opening){closeColumnOptions();return;}
  renderColumnOptions();$('columns-menu').hidden=false;$('columns-button').setAttribute('aria-expanded','true');placeColumnOptions();
  const first=$('column-options').querySelector('input:not(:disabled)');if(first)first.focus();
});
$('close-columns').addEventListener('click',()=>{closeColumnOptions();$('columns-button').focus();});
$('reset-columns').addEventListener('click',()=>{state.columns=columnDefinitions();state.columnWidthsManual=false;saveColumns();render();renderColumnOptions();});
$('column-options').addEventListener('change',event=>{
  const key=event.target.dataset.columnVisible;
  const column=state.columns.find(c=>c.key===key);if(!column)return;
  column.visible=column.key==='name'||event.target.checked;saveColumns();render();renderColumnOptions();
  if(!column.visible&&state.sort===column.key){state.sort='name';state.direction='asc';state.page=1;load();}
  const input=$('column-options').querySelector('[data-column-visible="'+key+'"]');if(input)input.focus();
});
$('column-options').addEventListener('click',event=>{
  const button=event.target.closest('[data-move]');if(!button)return;
  const index=state.columns.findIndex(c=>c.key===button.dataset.move),destination=index+Number(button.dataset.direction);
  if(index<0||destination<0||destination>=state.columns.length)return;
  const column=state.columns.splice(index,1)[0];state.columns.splice(destination,0,column);saveColumns();render();renderColumnOptions();
});
document.addEventListener('pointerdown',event=>{
  if(!$('columns-menu').hidden&&!$('columns-menu').contains(event.target)&&!$('columns-button').contains(event.target))closeColumnOptions();
  const handle=event.target.closest('[data-resize]');if(!handle||event.button!==0)return;
  const column=state.columns.find(c=>c.key===handle.dataset.resize);if(!column)return;
  event.preventDefault();columnDrag={...resizeSnapshot(column),startX:event.clientX,pointerId:event.pointerId,handle};
  handle.focus();if(handle.setPointerCapture)handle.setPointerCapture(event.pointerId);document.body.classList.add('resizing-columns');
});
document.addEventListener('pointermove',event=>{
  if(!columnDrag||event.pointerId!==columnDrag.pointerId)return;
  event.preventDefault();resizeFromSnapshot(columnDrag,columnDrag.startWidth+event.clientX-columnDrag.startX);
});
function endColumnDrag(event){
  if(!columnDrag||event.pointerId!==columnDrag.pointerId)return;
  const drag=columnDrag;columnDrag=null;document.body.classList.remove('resizing-columns');
  if(drag.handle.hasPointerCapture&&drag.handle.hasPointerCapture(drag.pointerId))drag.handle.releasePointerCapture(drag.pointerId);saveColumns();
}
document.addEventListener('pointerup',endColumnDrag);document.addEventListener('pointercancel',endColumnDrag);
$('recipient-headers').addEventListener('keydown',event=>{
  const handle=event.target.closest('[data-resize]');if(!handle)return;
  const column=state.columns.find(c=>c.key===handle.dataset.resize);if(!column)return;
  if(!['ArrowLeft','ArrowRight','Home'].includes(event.key))return;
  const snapshot=resizeSnapshot(column);
  if(event.key==='ArrowLeft'||event.key==='ArrowRight'){event.preventDefault();resizeFromSnapshot(snapshot,column.width+(event.key==='ArrowRight'?1:-1)*(event.shiftKey?50:10));}
  else if(event.key==='Home'){event.preventDefault();resizeFromSnapshot(snapshot,columnDefinitions().find(c=>c.key===column.key).width);}
  else return;
  applyColumnSizing();saveColumns();
});
document.addEventListener('keydown',event=>{if(event.key==='Escape'&&!$('columns-menu').hidden){event.preventDefault();closeColumnOptions();$('columns-button').focus();}});
window.addEventListener('scroll',placeColumnOptions,{passive:true});window.addEventListener('resize',placeColumnOptions);
$('recipient-headers').addEventListener('click',event=>{const button=event.target.closest('[data-sort]');if(!button)return;state.direction=state.sort===button.dataset.sort&&state.direction==='asc'?'desc':'asc';state.sort=button.dataset.sort;state.page=1;load();});
if(window.ResizeObserver){let previousWidth=0;new ResizeObserver(entries=>{const width=entries[0].contentRect.width;if(Math.abs(width-previousWidth)>1){previousWidth=width;applyColumnSizing();}}).observe(document.querySelector('.table-scroll'));}
window.addEventListener('ecp-auth-required',()=>{
  ++state.listSequence;++state.openSequence;++state.candidateSequence;
  Object.assign(state,{recipients:[],selected:null,activity:[],rowId:null,token:'',dirty:false,writable:false});
  ['recipient-rows','profile-fields','custom-attributes','readonly-attributes','diff','activity-rows','candidate-results','settings-content'].forEach(id=>html(id,''));
  ['upn','alias','primary','target','proxies'].forEach(id=>$(id).value='');
  $('editor-title').textContent='';$('editor-upn').textContent='';$('editor-avatar').textContent='';$('identity').textContent='Sign-in required';$('notice').hidden=true;
  ['total','user-count','shared-count'].forEach(id=>$(id).textContent='—');$('connection').textContent='Not signed in';
  lockPageScroll(false);['editor','add-dialog','overlay'].forEach(id=>$(id).hidden=true);document.querySelector('main').inert=false;document.querySelector('aside').inert=false;
});
window.EcpAuth.start().then(ready=>{if(ready)load();}).catch(error=>window.EcpAuth.fail(error));
