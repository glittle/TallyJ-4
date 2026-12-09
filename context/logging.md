# Logging

## Unmatched probe requests are counted, then summarized

**Status:** active  
**Evidence:** confirmed  
**Revisit when:** the SPA history fallback stops being the handler for non-API routes, or probe 404s need to be stored outside the process

Bot traffic requests paths that are not TallyJ endpoints. Logging each miss as its own warning or error, and sending each one to Sentry, hides real failures.

A request is unmatched only when the pipeline never ran an endpoint (framework 404, `HttpContext.Items["__RequestUnhandled"]`) or ASP.NET Core's method-rejection endpoint ran (405, display name `405 HTTP Method Not Supported`). Those hits are counted in memory per path: lowercase with the invariant culture, query and fragment removed, duplicate slashes collapsed. At most 200 distinct paths are kept; further paths and paths longer than 300 characters fold into an `other` bucket. Every five minutes, and again on shutdown, one Information line is written if the window was not empty: `Unmatched request summary (last 5 min): /index (5 calls), /account/billing (2 calls)`, highest count first. The hosting "request was not handled" line is filtered out. Warning and error logs emitted while that request is finishing are filtered out. A Sentry `BeforeSend` hook drops a non-exception event tagged for that request.

**Reason:** the noise is the path, not the individual call. A fixed-size counter is enough to see which probes are active without a database or a log line per hit. Invariant case folding matters on Windows hosts whose culture would lowercase `I` differently.

**Rejected alternative:** log every unmatched 404 at warning or error. That is the v3 noise this replaces.

**Rejected alternative:** treat every HTTP 404 as unmatched. Controller actions return 404 when an election, person, or similar row is missing. Those responses are handled by a matched endpoint and stay on the normal log and Sentry path. An exception that ends as 404 is an application error and is not counted.

**Rejected alternative:** count client routes such as `/account/billing`, `/index`, or `/wp-login.php`. `MapFallbackToFile` is the endpoint for those URLs (anything that is not `api/`, `systemhealth`, `hubs/`, `assets/`, `config.json`, or `og-image`). It returns the SPA shell so Vue Router can run. Counting it would record ordinary teller and voter navigation. Paths the fallback deliberately does not cover, such as `/systemhealth` or `/api/account/billing`, are the probes.

**Rejected alternative:** a denylist of known scanner paths. New probe URLs would still log one by one, and the denylist would fight the SPA fallback.

## HttpClient request logs omit webhook URLs

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #410  
**Revisit when:** remote logging stops putting a secret in the request URL

The console sink is Serilog. `Serilog:MinimumLevel:Override:System.Net.Http.HttpClient` is Warning. The same category is Warning under `Logging:LogLevel` so a non-Serilog sink does not write it either. Information logs from that category include the full request URL. The IFTTT webhook key is a path segment of that URL, not a query string. `RemoteLogService` records that a webhook is configured and does not write the URL.

**Rejected alternative:** leave the category at Information and redact query strings only. The key would still be logged.

## Operational audit is written after the response

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #495  
**Revisit when:** an operational audit row must exist before the client is told the mutation succeeded

A successful POST, PUT, PATCH, or DELETE still stores one `OperationalActivity` row, except auth and the other paths that already write their own. `AuditMiddleware` captures that row, then registers `Response.OnCompleted`. The insert uses a new scope, so it does not share the request `DbContext` and it does not run before the response is sent. A failure is logged at Error. The response stays successful, which is the same outcome as the previous catch that already swallowed an audit failure.

Create-ballot and election-load timings are Information lines: election and ballot guids, and milliseconds. No names, codes, or addresses. The audit timing line records the matched route template. It does not record the request path. Create ballot reads the location, the finalized stage, and the next number at that computer in one query, then one `SaveChanges`. It does not repair online numbers or load every ballot. A new paper ballot does not send SignalR.

**Reason:** on Azure SQL each `SaveChanges` is its own round trip. Awaiting the audit insert kept Add Ballot, and every other mutation, waiting after the business write had already committed.

**Rejected alternative:** start the insert and do not observe it. A failed write would leave no log line.

**Rejected alternative:** keep the audit insert on the request so the row exists before the 201. Nothing in the product reads that row before returning to the teller, and the extra round trip was part of the multi-second create.
