// Legacy K2 bug-report relay (old deployment, owned by the previous account).
// K2 builds released before the endpoint change still POST here: this just passes
// the request body unchanged to the new relay, so the mail is sent by the new account.
// Deploy: replace the old script's code with this > Deploy > Manage deployments >
//   edit (pencil) > Version: New version > Deploy (keeps the same /exec URL).

const NEW_RELAY = 'https://script.google.com/macros/s/AKfycbyiGcuAyjrjHCcMHk_hM96ghu4sNfBHRZ7Mvy2MssvfYdtyM4t2qj6d2zIQkgCe3-Sp0g/exec';

function doPost(e) {
  try {
    const resp = UrlFetchApp.fetch(NEW_RELAY, {
      method: 'post',
      contentType: 'text/plain',
      payload: e.postData.contents,
      followRedirects: true,
      muteHttpExceptions: true,
    });
    return ContentService.createTextOutput(resp.getContentText()).setMimeType(ContentService.MimeType.JSON);
  } catch (err) {
    return ContentService.createTextOutput(JSON.stringify({ ok: false, error: String(err) }))
      .setMimeType(ContentService.MimeType.JSON);
  }
}
