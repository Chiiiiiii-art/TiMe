# Task source

A task source is an HTTPS endpoint that gives TiMe your tasks and receives the time you spend on them. Any service can be a source as long as it speaks the two requests below. In Settings > Task Source, enter the URL and, if your endpoint needs one, a token.

## Requests

TiMe appends `today` or `time` to the URL you enter, then `&t=<token>` when a token is set. So a URL like `https://example.com/api?p=` becomes `https://example.com/api?p=today&t=...`. The token is stored in your local settings and is never written to the log.

### GET `today`

Returns every unfinished task, plus today's and tomorrow's events. TiMe lists the tasks planned for today and up to three you timed in the past week. The rest appear when the user searches, so a task you leave out can't be found.

```json
{
  "categories": [{ "name": "Thesis", "color": "#C9A227" }],
  "tasks": [
    { "id": "abc", "title": "Read chapter 3 sources", "cat": "Thesis", "step": null, "est": 60, "plan": "2026-12-15" }
  ],
  "events": [{ "start": "2026-12-15T16:00", "title": "Phone interview" }]
}
```

- `categories`: names TiMe offers when you group or assign work.
- `tasks`: `id` is required. `step` is the sub-step number or `null`. `est` is minutes. `plan` is the planned date, `yyyy-MM-dd`, or empty when there is none. Leave out finished tasks.
- `events`: local start time and a title.

Missing or malformed fields are ignored. If the response is not valid JSON, TiMe keeps what it had.

### POST `time`

Sent once per finished session. The body is JSON, sent as `text/plain`.

```json
{
  "taskId": "abc",
  "step": null,
  "start": "2026-12-15T09:00:00",
  "end": "2026-12-15T10:00:00",
  "seconds": 3600,
  "cat": "Thesis",
  "name": "Read chapter 3 sources",
  "kind": "work"
}
```

`kind` is `work` or `fun`. Window titles and anything else on your screen are never sent.

### Idempotency

`start` identifies a session. If the same `start` arrives twice, count it once. TiMe may resend after a dropped connection.

## Offline

Timing never depends on the network. Every session is saved to `log.tsv` first. Sessions that could not be sent wait in `pending.tsv` and go out, in order, the next time the source answers. Redirects are followed.

## Example relay: Google Apps Script

This relay reads `today` from a Drive file and appends each session to a second Drive file. It keeps the last 90 days and checks the token.

1. In Drive, create two files: `today.json` (your `today` response) and `time.jsonl` (empty). Copy each file's ID.
2. At script.google.com, create a project and paste the script below.
3. In Project Settings > Script Properties, add `TODAY_ID`, `TIME_ID`, and `TOKEN`.
4. Deploy > New deployment > Web app. Execute as you, access for anyone with the link.
5. In TiMe, set the URL to `https://script.google.com/macros/s/<deployment id>/exec?p=` and enter the token.

```javascript
function props_() { return PropertiesService.getScriptProperties(); }

function ok_(e) { return e.parameter.t === props_().getProperty('TOKEN'); }

function doGet(e) {
  if (!ok_(e) || e.parameter.p !== 'today') return ContentService.createTextOutput('{}');
  var text = DriveApp.getFileById(props_().getProperty('TODAY_ID')).getBlob().getDataAsString();
  return ContentService.createTextOutput(text).setMimeType(ContentService.MimeType.JSON);
}

function doPost(e) {
  if (!ok_(e) || e.parameter.p !== 'time') return ContentService.createTextOutput('denied');
  var lock = LockService.getScriptLock(); lock.waitLock(10000);
  try {
    var rec = JSON.parse(e.postData.contents);
    var file = DriveApp.getFileById(props_().getProperty('TIME_ID'));
    var cutoff = new Date(Date.now() - 90 * 86400000).toISOString().slice(0, 19);
    var kept = file.getBlob().getDataAsString().split('\n').filter(function (l) {
      if (!l) return false;
      var r = JSON.parse(l);
      return r.start !== rec.start && r.start >= cutoff; // same start replaces, so resends never double count
    });
    kept.push(JSON.stringify(rec));
    file.setContent(kept.join('\n') + '\n');
  } finally { lock.releaseLock(); }
  return ContentService.createTextOutput('ok');
}
```

Whatever reads `time.jsonl` should also treat `start` as the key.
