import { authService } from "@/services/authService";
import { TURNSTILE_SCRIPT_URL } from "@/domain/turnstile";
import { onBeforeUnmount, ref } from "vue";
import { useI18n } from "vue-i18n";

interface TurnstileRenderOptions {
  sitekey: string;
  action?: string;
  appearance?: "always" | "execute" | "interaction-only";
  execution?: "render" | "execute";
  language?: string;
  "refresh-expired"?: "auto" | "manual" | "never";
  callback?: (token: string) => void;
  "expired-callback"?: () => void;
  "error-callback"?: () => void;
  "timeout-callback"?: () => void;
}

interface TurnstileApi {
  render: (el: HTMLElement, options: TurnstileRenderOptions) => string;
  reset: (widgetId?: string) => void;
  remove: (widgetId: string) => void;
}

declare global {
  interface Window {
    turnstile?: TurnstileApi;
  }
}

let scriptPromise: Promise<void> | null = null;

export function resetTurnstileScriptForTests(): void {
  scriptPromise = null;
}

export function ensureTurnstileScript(): Promise<void> {
  if (window.turnstile) {
    return Promise.resolve();
  }
  if (scriptPromise) {
    return scriptPromise;
  }

  scriptPromise = new Promise((resolve, reject) => {
    const script = document.createElement("script");
    script.src = TURNSTILE_SCRIPT_URL;
    script.async = true;
    script.onload = () => resolve();
    script.onerror = () => {
      scriptPromise = null;
      reject(new Error("Turnstile script failed to load"));
    };
    document.head.appendChild(script);
  });
  return scriptPromise;
}

/**
 * Managed Turnstile widget that stays invisible until Cloudflare asks for a check.
 * <c>tokenForSubmit</c> is <c>undefined</c> when Turnstile is off (or still loading),
 * <c>null</c> when it is on and there is no token yet, and the token string otherwise.
 */
export function useTurnstile(action: string) {
  const { locale } = useI18n();
  const enabled = ref(false);
  const siteKey = ref<string | null>(null);
  const loaded = ref(false);
  const token = ref<string | null>(null);
  const failed = ref(false);
  const host = ref<HTMLElement | null>(null);
  let widgetId: string | null = null;

  function tokenForSubmit(): string | null | undefined {
    if (!loaded.value || !enabled.value) {
      return undefined;
    }
    return token.value ?? null;
  }

  function reset() {
    token.value = null;
    failed.value = false;
    if (widgetId && window.turnstile) {
      window.turnstile.reset(widgetId);
    }
  }

  function whenReady(timeoutMs = 8000): Promise<void> {
    if (loaded.value && (!enabled.value || token.value || failed.value)) {
      return Promise.resolve();
    }
    return new Promise((resolve) => {
      const timer = window.setTimeout(finish, timeoutMs);
      const stopLoaded = watchLoaded(finish);
      function finish() {
        window.clearTimeout(timer);
        stopLoaded();
        resolve();
      }
    });
  }

  function watchLoaded(onDone: () => void): () => void {
    const timer = window.setInterval(() => {
      if (loaded.value && (!enabled.value || token.value || failed.value)) {
        onDone();
      }
    }, 50);
    return () => window.clearInterval(timer);
  }

  async function renderWidget() {
    if (!enabled.value || !siteKey.value || !host.value || widgetId) {
      return;
    }
    await ensureTurnstileScript();
    if (!window.turnstile || !host.value) {
      failed.value = true;
      return;
    }
    const language =
      typeof locale === "string" ? locale : locale.value || "auto";
    widgetId = window.turnstile.render(host.value, {
      sitekey: siteKey.value,
      action,
      appearance: "interaction-only",
      execution: "render",
      language,
      "refresh-expired": "auto",
      callback: (value) => {
        token.value = value;
        failed.value = false;
      },
      "expired-callback": () => {
        token.value = null;
      },
      "error-callback": () => {
        token.value = null;
        failed.value = true;
      },
      "timeout-callback": () => {
        token.value = null;
        failed.value = true;
      },
    });
  }

  async function load() {
    try {
      const data = await authService.getSignInCapabilities();
      const config = data.turnstile;
      enabled.value = config?.enabled === true && !!config.siteKey;
      siteKey.value = enabled.value ? (config?.siteKey ?? null) : null;
    } catch {
      enabled.value = false;
      siteKey.value = null;
    } finally {
      loaded.value = true;
    }
  }

  onBeforeUnmount(() => {
    if (widgetId && window.turnstile) {
      window.turnstile.remove(widgetId);
      widgetId = null;
    }
  });

  return {
    enabled,
    failed,
    host,
    loaded,
    load,
    renderWidget,
    reset,
    tokenForSubmit,
    whenReady,
  };
}
