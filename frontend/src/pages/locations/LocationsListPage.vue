<script setup lang="ts">
import { useNotifications } from "@/composables/useNotifications";
import { Plus } from "@element-plus/icons-vue";
import { computed, onMounted, ref } from "vue";
import { useI18n } from "vue-i18n";
import { useRoute } from "vue-router";
import LocationForm from "../../components/locations/LocationForm.vue";
import { useLocationStore } from "../../stores/locationStore";
import type { LocationDto } from "../../types";
import {
  isOnlineLocationType,
  isReservedLocationType,
} from "@/utils/ballotStartRequirements";
import { useOnlineVotingGate } from "@/composables/useOnlineVotingGate";
import { useElectionStore } from "@/stores/electionStore";
import { formatLocationLabel } from "@/utils/locationDisplay";

const route = useRoute();
const locationStore = useLocationStore();
const electionStore = useElectionStore();
const onlineVotingGate = useOnlineVotingGate();
const hasOnlineLocationData = computed(() =>
  locationStore.locations.some(
    (location) =>
      isOnlineLocationType(location.locationType) &&
      (location.ballotsCollected ?? 0) > 0,
  ),
);
const hideOnlineLocations = computed(() =>
  onlineVotingGate.hidesTellerOnline(
    electionStore.currentElection,
    hasOnlineLocationData.value,
  ),
);
const { showErrorMessage } = useNotifications();
const { t } = useI18n();

const electionGuid = route.params.id as string;
const showLocationDrawer = ref(false);
const drawerMode = ref<"add" | "edit">("edit");
const editingLocation = ref<LocationDto | null>(null);
const loading = computed(() => locationStore.loading);
const sortedLocations = computed(() => {
  const locations = locationStore.sortedLocations;
  if (!hideOnlineLocations.value) {
    return locations;
  }
  return locations.filter(
    (location) => !isOnlineLocationType(location.locationType),
  );
});
const pagination = computed(() => locationStore.pagination);

const sort = ref({
  prop: "sortOrder",
  order: "ascending" as "ascending" | "descending",
});

const locationDrawerTitle = computed(() => {
  if (drawerMode.value === "add") {
    return t("locations.form.titleAdd");
  }
  if (!editingLocation.value) {
    return t("locations.form.titleEdit");
  }
  return t("locations.editDrawerTitle", {
    name: formatLocationLabel(t, editingLocation.value),
  });
});

onMounted(async () => {
  void onlineVotingGate.ensureLoaded();
  await loadLocations();
});

async function loadLocations(options?: { silent?: boolean }) {
  try {
    if (options?.silent) {
      await locationStore.fetchLocations(
        electionGuid,
        pagination.value.pageNumber,
        pagination.value.pageSize,
        { silent: true },
      );
    } else {
      await locationStore.fetchLocations(
        electionGuid,
        pagination.value.pageNumber,
        pagination.value.pageSize,
      );
    }
  } catch (error) {
    showErrorMessage(
      t("locations.error.failedToLoadLocations") +
        (error instanceof Error ? error.message : ""),
    );
  }
}

function handleAdd() {
  drawerMode.value = "add";
  editingLocation.value = null;
  showLocationDrawer.value = true;
}

function handleEdit(location: LocationDto) {
  drawerMode.value = "edit";
  editingLocation.value = location;
  showLocationDrawer.value = true;
}

function handleLocationDrawerClosed() {
  editingLocation.value = null;
}

function handleFormSuccess() {
  showLocationDrawer.value = false;
  editingLocation.value = null;
  // The store already has the saved row. Refresh in place so the table
  // overlay does not stay up for a second full read.
  void loadLocations({ silent: true });
}

function handleLocationDeleted() {
  showLocationDrawer.value = false;
  editingLocation.value = null;
  void loadLocations({ silent: true });
}

function handleSortChange({ prop, order }: any) {
  sort.value.prop = prop;
  sort.value.order = order;
}

async function handleSizeChange() {
  await loadLocations();
}

async function handlePageChange() {
  await loadLocations();
}

function formatCoordinate(coord: string | undefined): string {
  if (!coord) {
    return "";
  }
  const num = Number.parseFloat(coord);
  return Number.isNaN(num) ? coord : num.toFixed(4);
}

function isReservedLocation(location: LocationDto): boolean {
  return isReservedLocationType(location.locationType);
}

function locationRowClassName({ row }: { row: LocationDto }): string {
  return isReservedLocation(row) ? "is-reserved-location" : "";
}

/**
 * NotStarted is mapped to an empty string, and that empty string
 * becomes info. InProgress is warning. Complete is success. Verified
 * is not a location tally status. Anything else is info.
 */
function locationTallyTagType(status: string) {
  const typeMap: Record<string, any> = {
    NotStarted: "",
    InProgress: "warning",
    Complete: "success",
    Verified: "info",
  };
  return typeMap[status] || "info";
}
</script>

<template>
  <div class="locations-list-page">
    <el-card>
      <template #header>
        <div class="card-header">
          <div class="header-actions">
            <el-button type="primary" @click="handleAdd">
              <el-icon><Plus /></el-icon>
              {{ t("locations.button.addLocation") }}
            </el-button>
          </div>
        </div>
      </template>

      <div class="table-container">
        <el-table
          v-loading="loading"
          :data="sortedLocations"
          style="width: 100%"
          :row-class-name="locationRowClassName"
          @sort-change="handleSortChange"
        >
          <el-table-column
            prop="name"
            :label="$t('locations.form.name')"
            min-width="200"
            sortable="custom"
          >
            <template #default="scope">
              <div class="location-name-cell">
                <el-button
                  v-if="isReservedLocation(scope.row)"
                  type="primary"
                  link
                  class="reserved-location-name-button"
                  @click="handleEdit(scope.row)"
                >
                  <el-tag
                    type="info"
                    size="small"
                    effect="plain"
                    class="reserved-location-badge"
                  >
                    {{ formatLocationLabel($t, scope.row) }}
                  </el-tag>
                </el-button>
                <el-button
                  v-else
                  type="primary"
                  link
                  @click="handleEdit(scope.row)"
                >
                  {{ formatLocationLabel($t, scope.row) }}
                </el-button>
              </div>
            </template>
          </el-table-column>
          <el-table-column
            prop="contactInfo"
            :label="$t('locations.form.contactInfo')"
            min-width="200"
          >
            <template #default="scope">
              <span v-if="isReservedLocation(scope.row)">-</span>
              <span v-else>{{ scope.row.contactInfo || "-" }}</span>
            </template>
          </el-table-column>
          <el-table-column
            prop="locationTallyStatus"
            :label="$t('locations.tallyStatus')"
            width="150"
          >
            <template #default="scope">
              <el-tag
                v-if="scope.row.locationTallyStatus"
                :type="locationTallyTagType(scope.row.locationTallyStatus)"
              >
                {{ t(`locations.status.${scope.row.locationTallyStatus}`) }}
              </el-tag>
              <span v-else>-</span>
            </template>
          </el-table-column>
          <el-table-column
            prop="ballotsCollected"
            :label="$t('locations.form.ballots')"
            width="100"
            align="center"
            sortable="custom"
          >
            <template #default="scope">
              {{ scope.row.ballotsCollected || 0 }}
            </template>
          </el-table-column>
          <el-table-column
            prop="sortOrder"
            :label="$t('locations.form.sortOrder')"
            width="120"
            align="center"
            sortable="custom"
          >
            <template #default="scope">
              {{ scope.row.sortOrder ?? "-" }}
            </template>
          </el-table-column>
          <el-table-column
            :label="$t('locations.form.coordinates')"
            width="180"
          >
            <template #default="scope">
              <span
                v-if="scope.row.longitude && scope.row.latitude"
                class="coordinates"
              >
                {{ formatCoordinate(scope.row.longitude) }},
                {{ formatCoordinate(scope.row.latitude) }}
              </span>
              <span v-else>-</span>
            </template>
          </el-table-column>
        </el-table>

        <div v-if="pagination.totalPages > 1" class="pagination-container">
          <el-pagination
            v-model:current-page="pagination.pageNumber"
            v-model:page-size="pagination.pageSize"
            :page-sizes="[10, 20, 50, 100]"
            :total="pagination.totalCount"
            layout="total, sizes, prev, pager, next"
            @size-change="handleSizeChange"
            @current-change="handlePageChange"
          />
        </div>
      </div>
    </el-card>

    <el-drawer
      v-model="showLocationDrawer"
      :title="locationDrawerTitle"
      direction="rtl"
      size="50%"
      :lock-scroll="false"
      modal-class="location-form-drawer"
      @closed="handleLocationDrawerClosed"
    >
      <LocationForm
        v-if="showLocationDrawer && (drawerMode === 'add' || editingLocation)"
        :key="
          drawerMode === 'add'
            ? 'add-location'
            : (editingLocation?.locationGuid ?? 'edit')
        "
        :election-guid="electionGuid"
        :location="drawerMode === 'edit' ? editingLocation : null"
        :is-edit="drawerMode === 'edit'"
        :show-delete="drawerMode === 'edit'"
        @success="handleFormSuccess"
        @deleted="handleLocationDeleted"
        @cancel="showLocationDrawer = false"
      />
    </el-drawer>
  </div>
</template>

<style lang="less">
.locations-list-page {
  padding: 20px;

  .location-name-cell {
    display: inline-flex;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
  }

  .reserved-location-name-button {
    .reserved-location-badge {
      pointer-events: none;
      vertical-align: middle;
      font-size: calc(1em - 2px);
    }
  }

  .el-table .is-reserved-location {
    --el-table-tr-bg-color: var(--el-color-info-light-9);
  }
}

.card-header {
  display: flex;
  justify-content: space-between;
  align-items: center;
}

.header-left {
  flex: 1;
}

.header-actions {
  display: flex;
  gap: 12px;
}

.table-container {
  margin-top: 20px;
}

.pagination-container {
  margin-top: 20px;
  display: flex;
  justify-content: flex-end;
}

.coordinates {
  font-family: monospace;
  font-size: 0.9em;
}

.location-form-drawer {
  .el-drawer {
    transition: none;
  }
}
</style>
