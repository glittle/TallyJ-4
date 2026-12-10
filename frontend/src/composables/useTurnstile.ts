import { authService } from "@/services/authService";
import { TURNSTILE_SCRIPT_URL } from "@/domain/turnstile";
import { onBeforeUnmount, ref, watch } from "vue";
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

/** Result of waiting until capabilities are known. A missing widget is treated as off. */
export type TurnstileDecision =
  | { proceed: true; token?: string }
  | { proceed: false; messageKey: string };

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
 * tokenForSubmit waits until capabilities have loaded. It does not treat that wait as off.
 */
export function useTurnstile(action: string) {
  const { locale } = useI18n();
  const enabled = ref(false);
  const siteKey = ref<string | null>(null);
  const loaded = ref(false);
  const loadError = ref(false);
  const token = ref<string | null>(null);
  const failed = ref(false);
  const host = ref<HTMLElement | null>(null);
  let widgetId: string | null = null;
  let loadPromise: Promise<void> | null = null;
  const stopAutoWaits: Array<() => void> = [];

  function load(): Promise<void> {
    if (!loadPromise) {
      loadPromise = readCapabilities();
    }
    return loadPromise;
  }

  async function readCapabilities() {
    for (let attempt = 0; attempt < 2; attempt++) {
      try {
        const data = await authService.getSignInCapabilities();
        const config = data.turnstile;
        enabled.value = config?.enabled === true && !!config.siteKey;
        siteKey.value = enabled.value ? (config?.siteKey ?? null) : null;
        loadError.value = false;
        loaded.value = true;
        return;
      } catch {
        if (attempt === 0) {
          await new Promise((resolve) => setTimeout(resolve, 300));
        }
      }
    }
    enabled.value = false;
    siteKey.value = null;
    loadError.value = true;
    loaded.value = true;
  }

  async function tokenForSubmit(): Promise<TurnstileDecision> {
    await load();
    if (loadError.value) {
      return {
        proceed: false,
        messageKey: "auth.errors.turnstileReload",
      };
    }
    if (!enabled.value) {
      return { proceed: true };
    }
    if (token.value) {
      return { proceed: true, token: token.value };
    }
    return {
      proceed: false,
      messageKey: "auth.errors.turnstileNotReady",
    };
  }

  function reset() {
    token.value = null;
    failed.value = false;
    if (widgetId && window.turnstile) {
      window.turnstile.reset(widgetId);
    }
  }

  /**
   * Resolves when Turnstile is off, or when a token exists.
   * A capabilities failure resolves "stop". There is no timeout:
   * a share link waits until the check produces a token.
   */
  function whenAutoJoin(): Promise<"go" | "stop"> {
    return new Promise((resolve) => {
      let done = false;
      const finish = (result: "go" | "stop") => {
        if (done) {
          return;
        }
        done = true;
        stop();
        resolve(result);
      };
      const stop = watch(
        () =>
          [loaded.value, loadError.value, enabled.value, token.value] as const,
        ([isLoaded, error, isEnabled, current]) => {
          if (!isLoaded) {
            return;
          }
          if (error) {
            finish("stop");
            return;
          }
          if (!isEnabled || current) {
            finish("go");
          }
        },
        { immediate: true },
      );
      stopAutoWaits.push(() => finish("stop"));
    });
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

  onBeforeUnmount(() => {
    for (const stop of stopAutoWaits) {
      stop();
    }
    stopAutoWaits.length = 0;
    if (widgetId && window.turnstile) {
      window.turnstile.remove(widgetId);
      widgetId = null;
    }
  });

  return {
    enabled,
    failed,
    host,
    load,
    loadError,
    renderWidget,
    reset,
    tokenForSubmit,
    whenAutoJoin,
  };
}
