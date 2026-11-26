<%@ Page Language="C#" %>
<% Response.Cache.SetCacheability(System.Web.HttpCacheability.NoCache); Response.Cache.SetNoStore(); %>
<!doctype html>
<html lang="en">
<head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>ECP Lite · Recipient administration</title><link rel="stylesheet" href="assets/app.css"><link rel="manifest" href="app.webmanifest"><meta name="theme-color" content="#0078d4"><script src="assets/vendor/msal-browser.min.js" defer></script><script src="assets/auth.js" defer></script><script src="assets/app.js" defer></script></head>
<body>
<header><a class="brand" href="./"><span class="brand-mark">E</span><span>ECP <b>Lite</b></span></a><span class="header-divider"></span><span>Exchange recipient administration</span><div class="header-right"><span id="mode" class="badge">Connecting</span><span id="identity">Local workspace</span><button id="sign-out" class="button secondary" hidden>Sign out</button><span class="admin-avatar">AD</span></div></header>
<aside><div class="workspace-label">ON-PREMISES</div><nav><button class="nav-item active" data-view="recipients"><span>▤</span> Recipients</button><button class="nav-item" data-view="activity"><span>◷</span> Activity</button><button class="nav-item" data-view="settings"><span>⚙</span> Connection &amp; setup</button></nav><div class="sidebar-footer"><span class="status-dot"></span><span id="connection">Connecting</span><small>Local attributes. Cloud recipients.</small><span class="version">ECP Lite / v0.6.6</span></div></aside>
<section id="auth-panel" class="auth-panel" hidden><h1>ECP Lite</h1><p id="auth-message">Sign in with your assigned Microsoft Entra account.</p><button id="sign-in" class="button primary" hidden>Sign in with Microsoft</button></section>
<main hidden>
<div id="notice" role="status" hidden></div>
<section id="recipients-view">
<div class="breadcrumb">Organization <span>/</span> Recipients</div>
<div class="page-heading"><div><h1>Recipients</h1><p>Manage user and shared mailboxes in your Active Directory.</p></div></div>
<div id="demo-banner" class="info-banner" hidden><span class="info-icon">i</span><div><strong>Your local test environment</strong><br>Sample recipients only. Changes stay in this browser session.</div><span class="banner-tag">DEMO MODE</span></div>
<div class="metrics"><div><span>All recipients</span><strong id="total">—</strong><small>User and shared mailboxes only</small></div><div><span>User mailboxes</span><strong id="user-count">—</strong><small>Local and remote user mailboxes</small></div><div><span>Shared mailboxes</span><strong id="shared-count">—</strong><small>Local and remote shared mailboxes</small></div></div>
<div class="table-panel recipient-panel">
<div class="tabs"><button class="tab active" data-filter="all">All recipients</button><button class="tab" data-filter="users">User mailboxes</button><button class="tab" data-filter="shared">Shared mailboxes</button></div>
<div class="toolbar-sticky">
<div class="recipient-actions" role="toolbar" aria-label="Recipient actions">
<button class="button primary" id="add-recipient" aria-label="Add recipient" title="Add recipient"><span aria-hidden="true">＋</span><span class="tool-label">Add recipient</span></button>
<button class="button secondary" id="open-details" aria-label="Open details" title="Open details" disabled><span aria-hidden="true">✎</span><span class="tool-label">Open details</span></button>
<button class="button secondary" id="convert-recipient" aria-label="Convert mailbox type" title="Convert mailbox type" disabled><span aria-hidden="true">⇄</span><span class="tool-label">Convert mailbox type</span></button>
<button class="button secondary" id="refresh" aria-label="Refresh" title="Refresh"><span aria-hidden="true">↻</span><span class="tool-label">Refresh</span></button>

<label class="search toolbar-search"><span>⌕</span><input id="search" placeholder="Search recipients" aria-label="Search recipients"></label>
<button class="button secondary columns-icon" id="columns-button" aria-label="Columns" title="Customize columns" aria-controls="columns-menu" aria-expanded="false"><span aria-hidden="true">▥</span></button>
</div>
<div id="columns-menu" class="columns-menu" role="dialog" aria-label="Customize columns" hidden><div class="columns-menu-heading"><strong>Columns</strong><button id="close-columns" class="icon-button" aria-label="Close column options">×</button></div><p>Show columns, change their order or drag a header edge to resize.</p><div id="column-options"></div><button id="reset-columns" class="button secondary">Reset columns</button></div>
</div>
<div class="table-scroll"><table id="recipient-table"><colgroup id="recipient-colgroup"></colgroup><thead><tr id="recipient-headers"></tr></thead><tbody id="recipient-rows"></tbody></table></div>
<div class="list-result-summary" id="result-count"></div>
<div class="table-footer"><span id="range-label">Loading recipients…</span><div class="paging"><label>Rows <select id="page-size" aria-label="Rows per page"><option>25</option><option>50</option><option>100</option></select></label><button id="previous-page" class="button secondary" disabled aria-label="Previous page">‹</button><label>Page <input id="page-number" type="number" min="1" value="1" aria-label="Page number"></label><span id="page-total">of 1</span><button id="go-page" class="button secondary" type="button">Go</button><button id="next-page" class="button secondary" disabled aria-label="Next page">›</button></div></div>
</div>
<p class="footnote" id="scope-label"></p><p class="footnote">Changes apply to on-premises attributes. Directory synchronization controls when they appear in Microsoft 365.</p>
</section>
<section id="activity-view" hidden><div class="breadcrumb">Organization <span>/</span> Activity</div><h1>Activity</h1><p>Changes made during this browser session. Production audit records are stored on the server.</p><div class="table-panel"><table><thead><tr><th>Time</th><th>Recipient</th><th>Result</th></tr></thead><tbody id="activity-rows"></tbody></table></div></section>
<section id="settings-view" hidden><div class="breadcrumb">Organization <span>/</span> Connection &amp; setup</div><h1>Connection &amp; setup</h1><p>Configuration is managed by your administrator in web.config.</p><div class="setup-card" id="settings-content"></div><div class="setup-card"><h2>Directory administration</h2><p>Use Microsoft Entra application assignment or Windows Authentication, delegated directory permissions and a protected audit folder. Production writes require HTTPS; the local HTTP preview is read-only. Directory transport, port and certificate verification are configured in web.config.</p><p>Direct AD edits do not replace Exchange recipient cmdlet validation or Microsoft's support guarantees.</p><a href="https://learn.microsoft.com/en-us/exchange/manage-hybrid-exchange-recipients-with-management-tools" target="_blank" rel="noopener">Microsoft recipient management guidance ↗</a></div></section>
</main>
<div id="overlay" hidden></div>
<section id="editor" role="dialog" aria-modal="true" aria-labelledby="editor-title" hidden>
<div class="editor-top"><span>RECIPIENT DETAILS</span><button id="close-editor" class="icon-button" aria-label="Close recipient editor">×</button></div>
<div class="profile"><div class="avatar" id="editor-avatar"></div><div><h2 id="editor-title"></h2><p id="editor-upn"></p></div></div>
<div class="editor-actions"><span id="editor-type" class="type-pill"></span><button id="editor-convert" class="button secondary" type="button">Convert mailbox type</button></div>
<div class="editor-tabs"><button class="active" data-pane="general">General</button><button data-pane="profile" id="profile-tab">Profile</button><button data-pane="addresses">Additional mail addresses</button><button data-pane="custom">Custom attributes</button><button data-pane="extended">Extended properties</button></div>
<form id="editor-form"><div class="editor-body">
<div id="general-pane"><div class="section-label">MAILBOX SETTINGS</div>
<label>User principal name<input id="upn" type="email" maxlength="254"><small>userPrincipalName · changing this can affect sign-in and directory synchronization.</small></label>
<label>Alias<input id="alias" maxlength="64" required><small>mailNickname</small></label>
<label>Primary SMTP address<input id="primary" type="email" required><small>Updates mail and the uppercase SMTP proxy address.</small></label>
<label>Remote routing address<input id="target" placeholder="alias@tenant.mail.onmicrosoft.com"><small>targetAddress · routes mail to Exchange Online</small></label>
<label class="toggle-row"><span><strong>Hide from address lists</strong><small>Exclude this recipient from the global address list.</small></span><input type="checkbox" id="hidden"></label>
<label class="toggle-row"><span><strong>Require authenticated senders</strong><small>Reject messages from unauthenticated senders.</small></span><input type="checkbox" id="authenticated"></label>
<div id="provision-box" class="provision-box" hidden><strong>Add existing AD user as a remote mailbox</strong><p id="provision-description"></p><p>No AD account is created and no Microsoft 365 license is assigned.</p></div>
</div>
<div id="profile-pane" hidden><div id="profile-fields"></div><p class="profile-note">These are on-premises directory values. Their appearance in Microsoft 365 depends on your synchronization configuration.</p></div>
<div id="addresses-pane" hidden><div class="section-label">ADDITIONAL MAIL ADDRESSES</div><p>One address per line. Use <code>smtp:</code> for aliases. Existing X500, SIP and other address types are preserved.</p><label>Additional mail addresses<textarea id="proxies" rows="12" spellcheck="false" wrap="off"></textarea><small>The primary SMTP address is managed on the General tab.</small></label></div>
<div id="custom-pane" hidden><div class="section-label">CUSTOM ATTRIBUTES</div><div id="custom-attributes"></div></div>
<div id="extended-pane" hidden><div class="section-label">EXTENDED PROPERTIES</div><div id="readonly-attributes"></div></div>
<div id="editor-error" class="error" role="alert" hidden></div><div id="review" hidden><h3>Review changes</h3><div id="diff"></div><p>Review the values above, then apply the changes.</p></div>
</div><div class="editor-footer"><span id="save-hint">No pending changes</span><button type="button" class="button secondary" id="cancel">Cancel</button><button class="button primary" id="save" type="submit">Review changes</button></div></form>
</section>
<section id="add-dialog" role="dialog" aria-modal="true" aria-labelledby="add-title" hidden>
<div class="editor-top"><span>EXISTING ACTIVE DIRECTORY USER</span><button id="close-add" class="icon-button" aria-label="Close add recipient dialog">×</button></div>
<div class="add-body"><h2 id="add-title">Add recipient</h2><p>Find an existing AD user to enable as a remote mailbox. System accounts and existing Exchange recipients are excluded.</p>
<form id="candidate-form"><label for="candidate-search">Search Active Directory</label><div class="candidate-search-row"><input id="candidate-search" type="search" minlength="3" maxlength="120" placeholder="Enter at least 3 characters" autocomplete="off"><button class="button secondary" type="submit">Search</button></div></form>
<div class="add-type" role="group" aria-label="New mailbox type"><label><input type="radio" name="add-type" value="Regular" checked> User mailbox</label><label><input type="radio" name="add-type" value="Shared"> Shared mailbox</label></div>
<div id="candidate-message" role="status">Enter at least three characters to search.</div><div id="candidate-results" role="group" aria-label="Matching AD users"></div>
<div class="candidate-paging"><button id="candidate-previous" class="button secondary" disabled>Previous</button><span id="candidate-range"></span><button id="candidate-next" class="button secondary" disabled>Next</button></div>
<div id="add-error" class="error" role="alert" hidden></div></div>
<div class="editor-footer"><span id="add-hint"></span><button id="cancel-add" type="button" class="button secondary">Cancel</button><button id="add-continue" type="button" class="button primary" disabled>Continue</button></div>
</section>
</body></html>
