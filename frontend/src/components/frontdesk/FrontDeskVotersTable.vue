<script setup lang="ts">
import type { FrontDeskVoterDto } from "@/types/FrontDesk";
import {
  getVotingMethodLabel as labelVotingMethod,
  getVotingMethodTagType,
  isAcceptedOnlineBallotStatus,
  isPendingOnlineBallotStatus,
} from "@/utils/votingMethodLabels";
import {
  phoneSmsListHint,
  phoneSmsListLabel,
  phoneSmsListTagType,
  phoneWhatsAppListHint,
  phoneWhatsAppListLabel,
  phoneWhatsAppListTagType,
} from "@/utils/phoneOnlineVoterStatus";
import {
  ElAutoResizer,
  ElButton,
  ElTableV2,
  ElTag,
  type Column,
  type TableV2Instance,
} from "element-plus";
import { computed, h, nextTick, ref } from "vue";
import { useI18n } from "vue-i18n";

const props = withDefaults(
  defineProps<{
    voters: FrontDeskVoterDto[];
    loading: boolean;
    tableHeight: number;
    selectedIndex: number;
    rowHighlightVersion: number;
    highlightedPersonGuids: ReadonlySet<string>;
    electionFlags: any[];
    enableEnvelopeNumbers: boolean;
    hasActiveTeller: boolean;
    /** Shown when the filtered list matches nobody. */
    emptyText?: string;
    /** False hides SMS, WhatsApp, and the online-ballot status tag. */
    showOnlineVoting?: boolean;
    columnWidths: {
      fullName: number;
      method: number;
      sms: number;
      whatsApp: number;
      bahaiId: number;
      area: number;
      flags: number;
      time: number;
      envNum: number;
    };
  }>(),
  {
    showOnlineVoting: true,
  },
);

const emit = defineEmits<{
  rowClick: [voter: FrontDeskVoterDto];
  openEnvelope: [voter: FrontDeskVoterDto];
}>();

const { t } = useI18n();
const tableRef = ref<TableV2Instance | null>(null);

const tableData = computed(() => {
  void props.rowHighlightVersion;
  void props.highlightedPersonGuids.size;
  void props.selectedIndex;
  return props.voters.slice();
});

function getVotingMethodLabel(method?: string): string {
  return labelVotingMethod(method, t);
}

/**
 * Submitted and Processing are pending. Processed is accepted. Draft is
 * draft. Any other status, including empty, has no label.
 */
function onlineStatusLabel(status?: string): string | null {
  if (isPendingOnlineBallotStatus(status)) {
    return t("frontDesk.onlineStatus.pending");
  }
  if (isAcceptedOnlineBallotStatus(status)) {
    return t("frontDesk.onlineStatus.accepted");
  }
  if (status === "Draft") {
    return t("frontDesk.onlineStatus.draft");
  }
  return null;
}

const flagColorPalette = [
  "#8b5cf6",
  "#ec4899",
  "#14b8a6",
  "#f97316",
  "#06b6d4",
  "#a855f7",
];

function getFlagColor(flag: string, electionFlags: any[]): string {
  if (!electionFlags || electionFlags.length === 0) {
    return "#64748b";
  }
  const index = electionFlags.findIndex((f: any) => f === flag);
  return flagColorPalette[index % flagColorPalette.length] || "#64748b";
}

function getFlagAbbr(flag: string, electionFlags: any[]): string {
  const found = electionFlags?.find((f: any) => f === flag);
  return found?.abbr || flag.substring(0, 1).toUpperCase();
}

function hasFlag(voter: FrontDeskVoterDto, flag: string): boolean {
  if (!voter.flags) {
    return false;
  }
  return voter.flags
    .split(",")
    .map((f) => f.trim())
    .includes(flag);
}

function formatTimeShort(time?: string): string {
  if (!time) {
    return "";
  }
  return new Date(time).toLocaleTimeString();
}

function getRowClassName({
  rowData,
  rowIndex,
}: {
  rowData: FrontDeskVoterDto;
  rowIndex: number;
}) {
  const classes: string[] = [];
  if (rowIndex === props.selectedIndex) {
    classes.push("selected-row");
  }
  if (props.highlightedPersonGuids.has(rowData.personGuid)) {
    classes.push("recently-updated-row");
  }
  return classes.join(" ");
}

const rowEventHandlers = {
  onClick: ({ rowData }: { rowData: FrontDeskVoterDto }) =>
    emit("rowClick", rowData),
};

const columns = computed<Column<FrontDeskVoterDto>[]>(() => {
  const widths = props.columnWidths;
  const cols: Column<FrontDeskVoterDto>[] = [
    {
      key: "fullName",
      dataKey: "fullName",
      title: t("frontDesk.table.name"),
      width: widths.fullName,
    },
    {
      key: "method",
      title: t("frontDesk.table.method"),
      width: widths.method,
      cellRenderer: ({ rowData }) => {
        const methodTag = rowData.votingMethod
          ? h(
              ElTag,
              { type: getVotingMethodTagType(rowData.votingMethod) },
              () => getVotingMethodLabel(rowData.votingMethod),
            )
          : null;
        const onlineLabel =
          props.showOnlineVoting === false
            ? null
            : onlineStatusLabel(rowData.onlineBallotStatus);
        const onlineTag = onlineLabel
          ? h(
              ElTag,
              {
                type: isAcceptedOnlineBallotStatus(rowData.onlineBallotStatus)
                  ? "success"
                  : "warning",
                size: "small",
              },
              () => onlineLabel,
            )
          : null;
        if (!methodTag && !onlineTag) {
          return h("span", t("frontDesk.common.dash"));
        }
        return h("div", { class: "front-desk-method-cell" }, [
          methodTag,
          onlineTag,
        ]);
      },
    },
    ...(props.showOnlineVoting === false
      ? []
      : ([
          {
            key: "sms",
            title: t("frontDesk.table.sms"),
            width: widths.sms,
            cellRenderer: ({ rowData }: { rowData: FrontDeskVoterDto }) => {
              const hint = phoneSmsListHint(rowData.phoneOnlineVoter);
              if (hint === "none") {
                return h("span", t("frontDesk.common.dash"));
              }
              return h(
                ElTag,
                {
                  size: "small",
                  type: phoneSmsListTagType(hint),
                  class: `front-desk-sms-tag front-desk-sms-tag--${hint}`,
                },
                () => phoneSmsListLabel(rowData.phoneOnlineVoter, t),
              );
            },
          },
          {
            key: "whatsApp",
            title: t("frontDesk.table.whatsApp"),
            width: widths.whatsApp,
            cellRenderer: ({ rowData }: { rowData: FrontDeskVoterDto }) => {
              const hint = phoneWhatsAppListHint(rowData.phoneOnlineVoter);
              if (hint === "none") {
                return h("span", t("frontDesk.common.dash"));
              }
              return h(
                ElTag,
                {
                  size: "small",
                  type: phoneWhatsAppListTagType(hint),
                  class: `front-desk-whatsapp-tag front-desk-whatsapp-tag--${hint}`,
                },
                () => phoneWhatsAppListLabel(rowData.phoneOnlineVoter, t),
              );
            },
          },
        ] as Column<FrontDeskVoterDto>[])),
    {
      key: "bahaiId",
      dataKey: "bahaiId",
      title: t("frontDesk.table.bahaiId"),
      width: widths.bahaiId,
    },
    {
      key: "area",
      dataKey: "area",
      title: t("frontDesk.table.area"),
      width: widths.area,
    },
  ];

  if (props.enableEnvelopeNumbers) {
    cols.push({
      key: "envNum",
      title: t("frontDesk.table.envNum"),
      width: widths.envNum,
      align: "center",
      cellRenderer: ({ rowData }) =>
        h(
          ElButton,
          {
            link: true,
            type: "primary",
            size: "small",
            disabled: !props.hasActiveTeller,
            onClick: (event: MouseEvent) => {
              event.stopPropagation();
              emit("openEnvelope", rowData);
            },
          },
          () =>
            rowData.envNum !== null && rowData.envNum !== undefined
              ? String(rowData.envNum)
              : t("frontDesk.envelope.set"),
        ),
    });
  }

  if (props.electionFlags.length > 0) {
    cols.push({
      key: "flags",
      title: t("frontDesk.table.flags"),
      width: widths.flags,
      cellRenderer: ({ rowData }) => {
        if (!rowData.flags) {
          return h("span", t("frontDesk.common.dash"));
        }
        const activeFlags = props.electionFlags.filter((flag: any) =>
          hasFlag(rowData, flag.name || flag),
        );
        if (activeFlags.length === 0) {
          return h("span", t("frontDesk.common.dash"));
        }
        return h(
          "div",
          { class: "front-desk-flag-tags" },
          activeFlags.map((flag: any) => {
            const flagName = flag.name || flag;
            return h(
              ElTag,
              {
                key: flagName,
                size: "small",
                style: {
                  backgroundColor: getFlagColor(flagName, props.electionFlags),
                  color: "var(--color-text-inverse)",
                  borderColor: getFlagColor(flagName, props.electionFlags),
                },
              },
              () => getFlagAbbr(flagName, props.electionFlags),
            );
          }),
        );
      },
    });
  }

  cols.push({
    key: "time",
    title: t("frontDesk.table.time"),
    width: widths.time,
    cellRenderer: ({ rowData }) =>
      h(
        "span",
        rowData.registrationTime
          ? formatTimeShort(rowData.registrationTime)
          : t("frontDesk.common.dash"),
      ),
  });

  return cols;
});

function scrollToSelectedRow(rowIndex: number) {
  nextTick(() => {
    if (rowIndex >= 0 && tableRef.value) {
      tableRef.value.scrollToRow(rowIndex, "smart");
    }
  });
}

defineExpose({ scrollToSelectedRow });
</script>

<template>
  <div class="front-desk-voters-table" :style="{ height: `${tableHeight}px` }">
    <el-auto-resizer>
      <template #default="{ height, width }">
        <el-table-v2
          ref="tableRef"
          v-loading="loading"
          class="front-desk-table-v2"
          :columns="columns"
          :data="tableData"
          :width="width"
          :height="height"
          row-key="personGuid"
          :row-class="getRowClassName"
          :row-event-handlers="rowEventHandlers"
          :header-height="30"
          :row-height="30"
          scrollbar-always-on
          fixed
        >
          <template #empty>
            <el-empty v-if="!loading" :description="emptyText ?? ''" />
          </template>
        </el-table-v2>
      </template>
    </el-auto-resizer>
  </div>
</template>

<style lang="less">
.front-desk-voters-table {
  width: 100%;
  min-height: 200px;

  .front-desk-table-v2 {
    --el-table-border-color: var(--el-border-color-lighter);
    --el-table-header-bg-color: var(--el-fill-color-blank);
    --el-table-header-text-color: var(--el-text-color-secondary);
    font-size: var(--font-size-base);

    .el-table-v2__header-cell {
      font-weight: var(--font-weight-medium);
      font-size: var(--font-size-sm);
      text-transform: uppercase;
      letter-spacing: 0.02em;
    }

    .el-table-v2__row {
      cursor: pointer;
    }

    .el-table-v2__row.selected-row {
      background-color: var(--color-frontdesk-row-selected-bg) !important;
      color: var(--color-frontdesk-row-selected-text) !important;
    }

    .el-table-v2__row.recently-updated-row {
      animation: front-desk-row-highlight-fade 2s ease-out forwards;
    }
  }

  .el-tag {
    --el-tag-font-size: var(--font-size-sm);
    font-weight: normal;
  }

  .front-desk-flag-tags,
  .front-desk-method-cell {
    display: flex;
    flex-wrap: wrap;
    gap: 4px;
    align-items: center;
  }
}

@keyframes front-desk-row-highlight-fade {
  0%,
  70% {
    background-color: color-mix(
      in srgb,
      var(--color-frontdesk-row-highlight) 35%,
      var(--el-bg-color)
    ) !important;
  }
  100% {
    background-color: transparent !important;
  }
}
</style>
