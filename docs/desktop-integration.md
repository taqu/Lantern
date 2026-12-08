# Desktop integration (administrators and protocol reference)

[日本語](desktop-integration.ja.md)

Desktop integration lets authorized users open an indexed file with a local application through the
optional [Lantern Desktop Helper](desktop-helper.md). The actions are Open Original, Reveal in Folder,
Open Folder and Open in Editor (VS Code at the matching line). This page covers what administrators
enable, how authorization works and the protocol between the browser, the server and the Helper.

Desktop integration is **disabled by default**. A server that leaves it disabled behaves exactly as before.

## Enabling it

1. In `config/appsettings.json`:

   ```json
   "DesktopIntegration": {
     "Enabled": true,
     "ServerId": "office"
   }
   ```

2. In **Administration → Crawlers → Edit**, tick **Allow Desktop Helper Access** for each file crawler
   whose files may be opened on users' computers. This is separate from **Allow Document Access**
   (preview and download). Web crawlers never offer desktop actions.
3. Give users the **Server ID**, the server URL and, for each crawler, the **Root ID**. The crawler
   details page shows all three, plus a ready-to-copy `lantern-helper root add` command.

Restart Lantern after changing `appsettings.json`. Invalid values (for example a ticket lifetime outside
10–300 seconds) stop startup with a clear error.

### Options

| Setting | Default | Meaning |
|---------|---------|---------|
| `Enabled` | `false` | Master switch. When false, the endpoints answer `404 {"error":"disabled"}` and no desktop UI is rendered. |
| `ServerId` | `lantern` | Identifier carried in `lantern://` links. Users trust the server under this ID. Use lowercase letters, digits, `-` and `_`, and keep it stable. |
| `AllowAnonymousLaunchTickets` | `false` | By default only signed-in administrators get desktop actions. Set to true to also offer them to anonymous users of a trusted internal deployment. Crawler and operation rules still apply. |
| `AllowOpenOriginal` / `AllowRevealFile` / `AllowOpenDirectory` / `AllowOpenInEditor` | `true` | Turn individual operations off server-wide. |
| `LaunchTicketLifetimeSeconds` | `60` | Ticket validity, 10–300 s. |
| `MaxOutstandingTickets` | `1024` | Upper bound on unredeemed tickets held in memory. |
| `RateLimiting.Enabled` / `RequestsPerMinute` | `true` / `30` | Fixed one-minute window per client address, shared by issuance and redemption. |

## Authorization

The server authorizes every action twice. Nothing in the browser or the Helper can widen it.

**When a ticket is issued** (`POST /api/desktop/launch-tickets`, from the search page):

- desktop integration is enabled and the operation is allowed;
- the caller is an administrator (cookie session), or anonymous tickets are allowed;
- the request carries the antiforgery token, has a JSON body under 4 KB and contains no unknown fields;
- the document exists, belongs to a file crawler with **Allow Desktop Helper Access**, and its file
  still exists under the crawler root;
- for passage actions, the passage belongs to that document. Its line, page or slide is taken from the index.

**When the Helper redeems it** (`POST /api/desktop/launch-tickets/redeem`):

- the ticket is known, unexpired and not yet used. Redemption removes it atomically, so a ticket works once;
- the operation is still allowed, the crawler still allows desktop access and the file still exists;
- for an administrator's ticket, the administrator session that requested it is still current. Signing
  in again, revoking sessions or resetting the password rotates the session stamp and revokes
  outstanding tickets.

The server stores only a SHA-256 verifier of each ticket, in memory. Restarting the server invalidates
every outstanding ticket. Responses carry `Cache-Control: no-store`. The audit log records the outcome,
document ID, operation, requester kind, duration and an 8-character ticket reference. It never records
the ticket or an absolute path.

Lantern authorizes the action, and the user's own operating system account authorizes the file. The Helper
runs as the user, so a user who can't read `\\fileserver\projects` in Explorer can't open it through Lantern either.

## Protocol

### Activation URI

```text
lantern://open?version=1&server=<server-id>&ticket=<43-character base64url>
```

The URI must match exactly: no other parameters, duplicates, percent-encoding or fragment, and at most
512 characters. It never contains a path, a document ID or a server URL. The Helper looks up the server
URL in its own trusted-server list.

### Ticket issuance

```http
POST /api/desktop/launch-tickets
Content-Type: application/json
RequestVerificationToken: <antiforgery token>

{"documentId":"...","operation":"OpenInEditor","chunkId":"..."}
```

`200 {"activationUri":"lantern://open?...","expiresAt":"..."}`. Errors are `{"error":"<code>"}`:
`invalid_request`, `antiforgery`, `unsupported_operation` (400), `passage_mismatch` (400), `forbidden` (403),
`operation_disabled` (403), `not_found` (404), `unsupported_source` (422),
`too_many_outstanding_tickets` (429), `rate_limited` (429), `disabled` (404).

### Redemption

```http
POST /api/desktop/launch-tickets/redeem
Content-Type: application/json

{"ticket":"<43 characters>","protocolVersion":1}
```

The redemption endpoint needs no cookie or antiforgery token, because the single-use ticket is the
credential. A successful response is the launch descriptor:

```json
{
  "protocolVersion": 1,
  "documentId": "425a1b20...",
  "operation": "OpenInEditor",
  "source": {
    "kind": "Filesystem",
    "platform": "Windows",
    "rootId": "cb8fbeb8-0bb3-4d26-9e5a-8883d4e32036",
    "relativePath": "src/lighting.hlsl",
    "revision": { "lastWriteTimeUtc": "2026-12-04T07:46:30Z", "size": 243 }
  },
  "location": { "startLine": 42, "endLine": 57, "page": null, "slide": null },
  "displayName": "lighting.hlsl"
}
```

Errors: `invalid_request`, `unsupported_version`, `invalid_ticket` (400, unknown or already used),
`expired` (410), `revoked` (403), `not_found` (404), `rate_limited` (429), `disabled` (404).

The descriptor is parsed strictly. Unknown members or a wrong-case operation name are errors, and so is
a relative path with an empty, `.`, `..`, backslash, control or bidirectional-override component.
`rootId` is the crawler's ID. The Helper maps it only to a folder the user approved for that server.
`platform` is the server's platform, and the Helper validates path components for the platform it
runs on.

### Root identifiers

A crawler's ID never changes, so it serves as the stable root identifier. Changing a crawler's root
path keeps its Root ID, and users' approvals keep pointing at it. If the new root is a different
share, ask users to update their mapping with `lantern-helper root remove` and `root add`. Lantern
doesn't map server path prefixes to local prefixes automatically.

## Network and TLS

- The Helper connects to the server URL configured on the user's computer, using OS certificate
  validation and OS proxy settings. It doesn't follow redirects, so configure the exact public URL.
- Behind a reverse proxy, the redemption endpoint needs no special handling: it's a plain JSON POST
  without cookies. Do list the proxy in `Security:TrustedProxies`, though. The rate limit is counted per
  client address, and without forwarded addresses every user shares the proxy's single budget.
- `http://` is accepted by the Helper only for loopback addresses with explicit opt-in. Production
  deployments should use HTTPS (see [security.md](security.md)).

## Operating without the Helper

Lantern can't detect whether a user has the Helper, and doesn't try to. Users without it still see the
desktop actions, but a click does nothing, or the browser reports that no application handles `lantern:`.
The notice shown after each click says the Helper is required if nothing happens, and suggests
**Copy Path**. Preview, Download and Copy Path don't depend on desktop integration.

## Upgrading the server

The migration `AddFileCrawlerDesktopAccess` adds the per-crawler flag with value `false`. Existing
crawlers therefore gain no desktop access until an administrator enables it. Older Helpers keep working
while `protocolVersion` stays 1. A future incompatible version is rejected with `unsupported_version`
rather than misinterpreted.
