# Sign-in methods

Hosts choose which sign-in methods to offer in ordinary configuration (`appsettings`, `SignIn__Officers__Local`, or `TALLYJ_CONFIG_PATH`). No source edit and no Azure setting is required. IIS and Linux read the same keys.

Officer methods and voter methods are separate. Guest teller entry is not in this list. It stays the election passcode (`POST /api/auth/teller-login`), with the existing per-election lockout.

`GET /api/auth/sign-in-capabilities` is what the login pages use. It is the effective list: flag on, and outside Development and Testing the provider settings below are present. A flag does not invent missing credentials. Turning a method off rejects new sign-in calls. It does not sign anyone out.

The same response includes `turnstile.enabled` and `turnstile.siteKey`. Both `Turnstile:SiteKey` and `Turnstile:SecretKey` must be set or the widget stays off. The secret is not in this response. See `docs/DEPLOYMENT.md`.

## Keys and defaults

| Key | Default | Needs |
| --- | --- | --- |
| `SignIn:Officers:Local` | true | Nothing else. Password signup, login, the authenticator step, and password reset. Reset links use `ClientEnv:frontendUrl`, not the request host. |
| `SignIn:Officers:Google` | true | `ClientEnv:googleClientId` for One Tap. Redirect (`GET /api/auth/google/login`) also needs `GoogleClientSecret`. A client id alone still offers One Tap. |
| `SignIn:Officers:Facebook` | true | `ClientEnv:facebookAppId` |
| `SignIn:Officers:Kakao` | true | `ClientEnv:kakaoApiJsKey` |
| `SignIn:Officers:Telegram` | `ClientEnv:enableTelegramLogin` (false when unset) | `Telegram:BotToken` and `ClientEnv:telegramBotUsername` |
| `SignIn:Voters:Google` | true | `Google:ClientId` |
| `SignIn:Voters:Facebook` | true | `ClientEnv:facebookAppId` |
| `SignIn:Voters:Kakao` | true | `ClientEnv:kakaoApiJsKey` |
| `SignIn:Voters:Telegram` | true | `Telegram:BotToken` and `ClientEnv:telegramBotUsername` |
| `SignIn:Voters:EmailCode` | true | The existing mail sender |
| `SignIn:Voters:PhoneCode` | true | Turns the phone tab off when false, including every transport |
| `SignIn:Voters:Sms` | true | `Twilio:AccountSid`, `Twilio:AuthToken`, `Twilio:FromNumber` |
| `SignIn:Voters:Voice` | true | Same Twilio settings |
| `SignIn:Voters:WhatsApp` | true | `GreenApi:IdInstance` and `GreenApi:ApiToken` |
| `SignIn:Voters:DirectCode` | true | Nothing else |

Placeholder values that start with `<` do not count as configured.

If `SignIn:Officers:Telegram` is omitted, `ClientEnv:enableTelegramLogin` still decides officer Telegram. Set the new key when it should differ.

If every officer method is off, the officer login page says so instead of showing an empty form. Leave `SignIn:Officers:Local` true unless another officer method is configured. Voter methods may all be off; in-person elections do not need one.

`onlineVotingSupported` on that same response is true when any voter login remains: Google, Facebook, Kakao, Telegram, email code, SMS, voice, WhatsApp, or a direct code. Phone code alone is not a login. When it is false, the landing page has no voter login, election setup has no online voting tab, and the online-voting routes answer `voting.auth.methodDisabled`. Logout still clears a voter cookie. The browser retries that capabilities request once. If both fail, the gate stays unloaded and the next page tries again. Each election then chooses `UseOnlineVoting` in setup. Front Desk, Monitor, people messages, and the header chip follow that choice for new online voting. Ballots already submitted, recorded Online or Kiosk labels, and a close control for an open window stay. The kiosk switch cannot be turned on, and a new kiosk code is refused, only when every voter login is off, because kiosk sign-in is DirectCode. A flagged voter list, a frozen election or owner, or an owner restriction sets `onlineVotingSuspended`. Setup keeps the online switch visible with a short note, and the owner cannot turn that switch on until a super admin clears the restriction. Kiosk stays available on that election when the host still offers a voter login: the kiosk switch can be turned on, a teller can mint a code, and that code can sign in and submit. Email, phone, and the external voter buttons stay refused. Send caps do not set that bit. Creating an election also treats an owner freeze (`SendsFrozen`) as that restriction.

## Example

Password for officers, and only email codes for voters:

```json
"SignIn": {
  "Officers": {
    "Local": true,
    "Google": false,
    "Facebook": false,
    "Kakao": false,
    "Telegram": false
  },
  "Voters": {
    "Google": false,
    "Facebook": false,
    "Kakao": false,
    "Telegram": false,
    "EmailCode": true,
    "PhoneCode": false,
    "DirectCode": false
  }
}
```

Environment form: `SignIn__Voters__Sms=false`.
