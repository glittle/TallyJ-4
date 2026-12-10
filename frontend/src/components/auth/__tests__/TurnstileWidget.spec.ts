import { flushPromises, mount } from "@vue/test-utils";
import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { beforeEach, describe, expect, it, vi } from "vitest";
import TurnstileWidget from "../TurnstileWidget.vue";
import {
  ensureTurnstileScript,
  resetTurnstileScriptForTests,
} from "@/composables/useTurnstile";
import { TURNSTILE_SCRIPT_URL } from "@/domain/turnstile";
import { i18n } from "@/test/setup";
import { authService } from "@/services/authService";

vi.mock("@/services/authService", () => ({
  authService: {
    getSignInCapabilities: vi.fn(),
  },
}));

const capabilities = vi.mocked(authService.getSignInCapabilities);

function installTurnstile() {
  const render = vi.fn(
    (
      _el: HTMLElement,
      options: {
        sitekey: string;
        action?: string;
        appearance?: string;
        "refresh-expired"?: string;
        callback?: (token: string) => void;
        "expired-callback"?: () => void;
      },
    ) => {
      options.callback?.("fresh-token");
      return "widget-1";
    },
  );
  window.turnstile = {
    render,
    reset: vi.fn(),
    remove: vi.fn(),
  };
  return render;
}

async function mountWidget(action = "account-recovery") {
  const wrapper = mount(TurnstileWidget, {
    props: { action },
    global: { plugins: [i18n] },
  });
  await flushPromises();
  return wrapper;
}

describe("TurnstileWidget", () => {
  beforeEach(() => {
    resetTurnstileScriptForTests();
    delete window.turnstile;
    document
      .querySelectorAll('script[src*="challenges.cloudflare.com"]')
      .forEach((node) => node.remove());
    capabilities.mockReset();
  });

  it("does not render or load the script when Turnstile is off", async () => {
    capabilities.mockResolvedValue({
      officers: {
        local: true,
        google: false,
        facebook: false,
        kakao: false,
        telegram: false,
      },
      voters: {
        google: false,
        facebook: false,
        kakao: false,
        telegram: false,
        emailCode: true,
        phoneCode: true,
        sms: true,
        voice: true,
        whatsApp: true,
        directCode: true,
      },
      turnstile: { enabled: false, siteKey: null },
    });

    const wrapper = await mountWidget();

    expect(wrapper.find('[data-testid="turnstile-widget"]').exists()).toBe(
      false,
    );
    expect(
      document.querySelector('script[src*="challenges.cloudflare.com"]'),
    ).toBeNull();
  });

  it("renders the managed widget with the always-pass test key when Turnstile is on", async () => {
    const render = installTurnstile();
    capabilities.mockResolvedValue({
      officers: {
        local: true,
        google: false,
        facebook: false,
        kakao: false,
        telegram: false,
      },
      voters: {
        google: false,
        facebook: false,
        kakao: false,
        telegram: false,
        emailCode: true,
        phoneCode: false,
        sms: false,
        voice: false,
        whatsApp: false,
        directCode: false,
      },
      turnstile: {
        enabled: true,
        siteKey: "1x00000000000000000000AA",
      },
    });

    const wrapper = await mountWidget("voter-code");

    expect(wrapper.find('[data-testid="turnstile-widget"]').exists()).toBe(
      true,
    );
    expect(render).toHaveBeenCalledTimes(1);
    const options = render.mock.calls[0][1];
    expect(options.sitekey).toBe("1x00000000000000000000AA");
    expect(options.action).toBe("voter-code");
    expect(options.appearance).toBe("interaction-only");
    expect(options["refresh-expired"]).toBe("auto");
    expect(await wrapper.vm.tokenForSubmit()).toEqual({
      proceed: true,
      token: "fresh-token",
    });

    options["expired-callback"]?.();
    expect(await wrapper.vm.tokenForSubmit()).toEqual({
      proceed: false,
      messageKey: "auth.errors.turnstileNotReady",
    });
    options.callback?.("refreshed-token");
    expect(await wrapper.vm.tokenForSubmit()).toEqual({
      proceed: true,
      token: "refreshed-token",
    });
    expect(
      document.querySelector('script[src*="challenges.cloudflare.com"]'),
    ).toBeNull();
  });

  it("loads the Cloudflare script only when the API is not already on the page", async () => {
    const appended: HTMLScriptElement[] = [];
    const append = vi
      .spyOn(document.head, "appendChild")
      .mockImplementation((node) => {
        if (node instanceof HTMLScriptElement) {
          appended.push(node);
          queueMicrotask(() => node.dispatchEvent(new Event("load")));
        }
        return node;
      });

    await ensureTurnstileScript();

    expect(appended).toHaveLength(1);
    expect(appended[0].src).toBe(TURNSTILE_SCRIPT_URL);
    expect(appended[0].async).toBe(true);
    append.mockRestore();
  });

  it("is not referenced from index.html", () => {
    const html = readFileSync(
      resolve(
        dirname(fileURLToPath(import.meta.url)),
        "../../../../index.html",
      ),
      "utf8",
    );
    expect(html).not.toContain("challenges.cloudflare.com");
  });
});
