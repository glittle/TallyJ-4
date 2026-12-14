import { describe, expect, it } from "vitest";
import { mount } from "@vue/test-utils";
import { reactive } from "vue";
import ElementPlus from "element-plus";
import { i18n } from "@/test/setup";
import ElectionFormTabs from "../ElectionFormTabs.vue";
import type { UpdateElectionDto } from "@/types";

describe("ElectionFormTabs restricted online voting", () => {
  it("shows a note and does not let the owner turn online voting on", async () => {
    const model = reactive<UpdateElectionDto>({
      name: "Restricted",
      votingMethods: "P",
      useOnlineVoting: false,
    });

    const wrapper = mount(ElectionFormTabs, {
      props: {
        modelValue: model,
        availableElections: [],
        forceBasicTab: true,
        onlineVotingSuspended: true,
      },
      global: { plugins: [i18n, ElementPlus] },
    });

    const onlineTab = wrapper
      .findAll(".el-tabs__item")
      .find((tab) => tab.text().includes("Online"));
    expect(onlineTab).toBeTruthy();
    await onlineTab!.trigger("click");

    expect(
      wrapper.get('[data-testid="online-voting-restricted"]').text(),
    ).toContain("restricted");

    const onlineSwitch = wrapper
      .findAll(".el-form-item")
      .find((item) => item.text().includes("Use online voting"))
      ?.find(".el-switch");
    expect(onlineSwitch?.classes()).toContain("is-disabled");
    await onlineSwitch!.trigger("click");
    expect(model.useOnlineVoting).toBe(false);

    const kioskSwitch = wrapper.get('[data-testid="election-kiosk-toggle"]');
    expect(kioskSwitch.classes()).not.toContain("is-disabled");
    await kioskSwitch.trigger("click");
    expect(model.votingMethods).toContain("K");
    expect(model.useOnlineVoting).toBe(true);
  });

  it("hides the online voting tab when the host does not support it", () => {
    const model = reactive<UpdateElectionDto>({
      name: "Paper",
      votingMethods: "P",
      useOnlineVoting: false,
    });

    const wrapper = mount(ElectionFormTabs, {
      props: {
        modelValue: model,
        availableElections: [],
        forceBasicTab: true,
        hostSupportsOnlineVoting: false,
      },
      global: { plugins: [i18n, ElementPlus] },
    });

    const onlineTab = wrapper
      .findAll(".el-tabs__item")
      .find((tab) => tab.text().includes("Online"));
    expect(onlineTab).toBeUndefined();
    expect(wrapper.text()).toContain("Expected phone countries");
    const kioskSwitch = wrapper.get('[data-testid="election-kiosk-toggle"]');
    expect(kioskSwitch.classes()).toContain("is-disabled");
    const placeholder = wrapper
      .findAll("input")
      .map((input) => input.attributes("placeholder"))
      .find((value) => value?.startsWith("Extra codes"));
    expect(placeholder).toBe("Extra codes, such as K");
    expect(wrapper.text()).not.toContain("Also turns on online voting");
    expect(wrapper.text()).not.toContain("such as kiosk, online");
  });
});
