'use strict';
msalRedirectBridge.broadcastResponseToMainFrame().catch(()=>{document.getElementById('redirect-status').textContent='Sign-in could not be completed. Return to ECP Lite and start sign-in again.';});
