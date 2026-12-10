import { beforeEach, describe, expect, it, vi } from "vitest";
import { flushPromises, mount } from "@vue/test-utils";
import ElementPlus from "element-plus";
import { createRouter, createWebHistory } from "vue-router";
import TellerJoinPage from "./TellerJoinPage.vue";
import { i18n, pinia } from "@/test/setup";
import { authService } from "@/services/authService";
import { electionService } from "@/services/electionService";
import { getApiPublicElections } from "@/api/gen/configService";
import { resetTurnstileScriptForTests } from "@/composables/useTurnstile";

const { tellerLogin, showErrorMessage } = vi.hoisted(() => ({
  tellerLogin: vi.fn(),
  showErrorMessage: vi.fn(),
}));

vi.mock("@/stores/authStore", () => ({
  useAuthStore: () => ({
    tellerLogin,
  }),
}));

vi.mock("@/composables/useNotifications", () => ({
  useNotifications: () => ({
    showSuccessMessage: vi.fn(),
    showErrorMessage,
  }),
}));

vi.mock("@/services/signalrService", () => ({
  signalrService: {
    connectToPublicHub: vi.fn(async () => ({ on: vi.fn() })),
    joinPublicGroup: vi.fn(async () => undefined),
    leavePublicGroup: vi.fn(async () => undefined),
    disconnect: vi.fn(async () => undefined),
  },
}));

vi.mock("@/api/gen/configService", () => ({
  getApiPublicElections: vi.fn(),
}));

const electionGuid = "11111111-1111-1111-1111-111111111111";

describe("TellerJoinPage auto-join", () => {
  beforeEach(() => {
    resetTurnstileScriptForTests();
    tellerLogin.mockReset();
    showErrorMessage.mockReset();
    tellerLogin.mockResolvedValue({
      electionGuid,
      electionName: "Share link election",
    });
    vi.mocked(getApiPublicElections).mockResolvedValue({
      data: {
        data: [
          {
            electionGuid,
            name: "Share link election",
          },
        ],
      },
    } as never);
    vi.spyOn(electionService, "getById").mockRejectedValue(new Error("skip"));
  });

  it("waits for a Turnstile token before joining from a share link", async () => {
    let release: (value: unknown) => void = () => {};
    const pending = new Promise((resolve) => {
      release = resolve;
    });
    vi.spyOn(authService, "getSignInCapabilities").mockReturnValue(
      pending as never,
    );

    let options: {
      callback?: (token: string) => void;
    } = {};
    window.turnstile = {
      render: (_el, renderOptions) => {
        options = renderOptions;
        return "widget-1";
      },
      reset: vi.fn(),
      remove: vi.fn(),
    };

    const router = createRouter({
      history: createWebHistory(),
      routes: [
        {
          path: "/teller-join/:accessCode?/:electionGuid?",
          component: TellerJoinPage,
        },
        { path: "/elections/:id", component: { template: "<div />" } },
        { path: "/", component: { template: "<div />" } },
      ],
    });
    await router.push(
      "/teller-join/11111111111111111111111111111111?c=join-code",
    );
    await router.isReady();

    mount(TellerJoinPage, {
      global: { plugins: [pinia, router, i18n, ElementPlus] },
    });
    await flushPromises();

    expect(tellerLogin).not.toHaveBeenCalled();
    expect(showErrorMessage).not.toHaveBeenCalled();

    release({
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
        emailCode: false,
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
    await flushPromises();

    expect(tellerLogin).not.toHaveBeenCalled();
    expect(showErrorMessage).not.toHaveBeenCalled();

    options.callback?.("join-token");
    await flushPromises();

    expect(tellerLogin).toHaveBeenCalledWith(
      electionGuid,
      "join-code",
      "join-token",
    );
    expect(showErrorMessage).not.toHaveBeenCalled();
  });
});
