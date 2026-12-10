/** Header the API reads. The value is the Turnstile token, never the secret. */
export const TURNSTILE_HEADER = "CF-Turnstile-Response";

/** Loaded only by pages that mount the widget, and only when Turnstile is on. */
export const TURNSTILE_SCRIPT_URL =
  "https://challenges.cloudflare.com/turnstile/v0/api.js?render=explicit";

/** Same action names as TurnstileVerifier.Actions. A token for one action is refused for another. */
export const TurnstileAction = {
  voterCode: "voter-code",
  passwordReset: "password-reset",
  resetPassword: "reset-password",
  tellerJoin: "teller-join",
  register: "register",
  registerInvite: "register-invite",
} as const;

export function turnstileHeaders(
  token?: string,
): Record<string, string> | undefined {
  if (!token) {
    return undefined;
  }
  return { [TURNSTILE_HEADER]: token };
}
