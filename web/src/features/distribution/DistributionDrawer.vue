<script setup lang="ts">
import {
  NButton,
  NInput,
  NDrawer,
  NDrawerContent,
  NAlert,
  NTabs,
  NTabPane,
  NTag,
  NEmpty,
  NDropdown,
} from "naive-ui";
import {
  Plus,
  Copy,
  History,
  Ellipsis,
  Link2,
  Link2Off,
  Trash2,
  ChevronRight,
} from "lucide-vue-next";
import SharePanel from "../sharing/SharePanel.vue";
import HistoryList from "../../components/HistoryList.vue";
import { useStore } from "../../stores/store";
import { dateText } from "../../utils/dateText";
import { useSubscriptionLinks } from "./useSubscriptionLinks";
const { id, name } = defineProps<{
  id: string;
  name: string;
  shared?: boolean;
  blocked?: boolean;
  missing?: boolean;
}>();
defineEmits<{ close: [] }>();
const s = useStore();
const { note, logId, visible, links, create, link, more, deleteRevoked } =
  useSubscriptionLinks(id);
function client(agent: string) {
  const browser = /Edg\//.test(agent)
    ? "Edge"
    : /Firefox\//.test(agent)
      ? "Firefox"
      : /Chrome\//.test(agent)
        ? "Chrome"
        : /Safari\//.test(agent)
          ? "Safari"
          : "";
  const os = /Android/.test(agent)
    ? "Android"
    : /iPhone|iPad/.test(agent)
      ? "iOS"
      : /Windows/.test(agent)
        ? "Windows"
        : /Macintosh/.test(agent)
          ? "macOS"
          : /Linux/.test(agent)
            ? "Linux"
            : "";
  return browser
    ? [browser, os].filter(Boolean).join(" / ")
    : agent.split("/")[0] || "未知客户端";
}
</script>
<template>
  <n-drawer show width="min(580px,100vw)" @update:show="$emit('close')">
    <n-drawer-content :title="'分发 · ' + name" closable>
      <n-alert v-if="s.error" type="error">{{ s.error }}</n-alert>
      <n-tabs
        type="line"
        class="distribution"
        @update:value="
          visible = undefined;
          s.error = '';
        "
      >
        <n-tab-pane name="links" :tab="'订阅链接 · ' + links.length">
          <n-alert v-if="missing || blocked" type="warning">{{
            missing
              ? "缺少依赖授权，补齐后原链接可恢复下载。"
              : "已暂停分发，构建成功后原链接可恢复下载。"
          }}</n-alert>
          <form
            v-if="!missing"
            class="new-link"
            @submit.prevent="s.run(create, '已创建链接', 'create-link')"
          >
            <n-input
              v-model:value.trim="note"
              placeholder="设备名称（可选）"
              :input-props="{ 'aria-label': '备注' }"
              clearable
            />
            <n-button
              attr-type="submit"
              type="primary"
              :loading="s.busy('create-link')"
              ><Plus />创建链接</n-button
            >
          </form>
          <n-empty
            v-if="!links.length && !s.busy('links-' + id)"
            description="暂无订阅链接"
          />
          <article
            v-for="l in links"
            :key="l.id"
            class="device"
            :class="{ revoked: l.revoked }"
          >
            <div class="device-head">
              <div class="record-heading">
                <component
                  :is="l.revoked ? Link2Off : Link2"
                  :size="17"
                  aria-hidden="true"
                /><b>{{ l.note || "未备注" }}</b>
                <n-tag
                  size="small"
                  :bordered="false"
                  :type="
                    l.revoked
                      ? 'default'
                      : missing || blocked
                        ? 'warning'
                        : 'success'
                  "
                  >{{
                    l.revoked
                      ? "已吊销"
                      : missing || blocked
                        ? "已暂停"
                        : "有效"
                  }}</n-tag
                >
              </div>
              <div class="device-actions">
                <n-button
                  v-if="!l.revoked"
                  size="small"
                  type="primary"
                  secondary
                  @click="s.run(() => link(l.id, true))"
                  ><Copy />复制链接</n-button
                >
                <n-button
                  size="small"
                  :quaternary="logId !== l.id"
                  :secondary="logId === l.id"
                  :aria-expanded="logId === l.id"
                  @click="logId = logId === l.id ? '' : l.id"
                  ><History />访问记录</n-button
                >
                <n-dropdown
                  v-if="!l.revoked"
                  trigger="click"
                  :options="[
                    {
                      label: visible?.id === l.id ? '隐藏链接' : '查看链接',
                      key: 'view',
                    },
                    { type: 'divider', key: 'divider' },
                    {
                      label: '永久吊销',
                      key: 'revoke',
                      props: { style: { color: 'var(--danger)' } },
                    },
                  ]"
                  @select="
                    (key: string) =>
                      s.run(() => more(key, l.id, l.note || '未备注'))
                  "
                >
                  <n-button quaternary size="small" aria-label="更多操作"
                    ><Ellipsis
                  /></n-button>
                </n-dropdown>
                <n-button
                  v-else
                  size="small"
                  type="error"
                  quaternary
                  @click="s.run(() => deleteRevoked(l.id, l.note))"
                  ><Trash2 />删除</n-button
                >
              </div>
            </div>
            <n-input
              v-if="visible?.id === l.id"
              readonly
              :value="visible.url"
              :input-props="{ 'aria-label': '订阅链接' }"
              @focus="($event.target as HTMLInputElement).select()"
            />
            <section v-if="logId === l.id" class="visits" aria-label="访问记录">
              <!-- @vue-generic {import("../../api/models").Types["Access"]} -->
              <HistoryList
                v-slot="{ item: log }"
                :path="'tokens/' + l.id + '/logs'"
                empty="暂无访问记录"
              >
                <details class="visit">
                  <summary>
                    <time>{{ dateText(log.created) }}</time>
                    <n-tag
                      size="small"
                      :bordered="false"
                      :type="
                        Number(log.status) >= 400
                          ? 'error'
                          : Number(log.status) === 304
                            ? 'info'
                            : 'success'
                      "
                      >{{ log.status }}</n-tag
                    >
                    <span class="ip">{{ log.ip || "—" }}</span><span
                      class="client"
                      >{{ client(log.agent) }}</span
                    ><ChevronRight :size="16" />
                  </summary>
                  <p>{{ log.agent || "未提供客户端信息" }}</p>
                </details>
              </HistoryList>
            </section>
          </article>
        </n-tab-pane>
        <n-tab-pane v-if="!shared" name="share" tab="共享管理"
          ><SharePanel :id="id"
        /></n-tab-pane>
      </n-tabs>
    </n-drawer-content>
  </n-drawer>
</template>
<style scoped>
.distribution {
  container-type: inline-size;
}
.new-link,
.device-actions,
.device-head {
  display: flex;
  align-items: center;
  gap: 8px;
}
.new-link {
  padding: 10px 0 20px;
}
.device {
  border-top: 1px solid var(--line);
  padding: 18px 0;
  gap: 12px;
}
.device-head {
  justify-content: space-between;
  display: grid;
  grid-template-columns: minmax(0, 1fr) auto;
}
.device-actions {
  gap: 2px;
}
.device-actions svg {
  width: 16px;
  height: 16px;
}
.device-actions .n-button {
  padding-inline: 9px;
}
.record-heading {
  flex-wrap: nowrap;
  color: var(--accent);
}
.record-heading svg {
  flex: none;
}
.record-heading b {
  min-width: 0;
  text-wrap: pretty;
  font-size: 15px;
  color: var(--ink);
}
.revoked .record-heading,
.revoked b {
  color: var(--muted);
}
.visits {
  padding: 4px 14px;
  background: var(--bg);
  border-radius: 10px;
  min-width: 0;
}
.visits :deep(.n-empty),
.distribution :deep(.n-empty) {
  padding: 24px 0;
}
.visit + .visit {
  border-top: 1px solid var(--line);
}
.visit summary {
  display: grid;
  grid-template-columns: auto auto 1fr 16px;
  align-items: center;
  gap: 3px 10px;
  cursor: pointer;
  list-style: none;
  padding: 10px 0;
  font-size: 13px;
  font-variant-numeric: tabular-nums;
}
.visit summary::-webkit-details-marker {
  display: none;
}
.visit svg {
  grid-column: 4;
  grid-row: 1/3;
  color: var(--muted);
}
.visit[open] svg {
  transform: rotate(90deg);
}
.visit p {
  font-size: 13px;
  padding-bottom: 12px;
}
.visit .client {
  grid-column: 1/4;
  color: var(--muted);
  white-space: nowrap;
  text-overflow: ellipsis;
  overflow: hidden;
}
.visits :deep(.row) {
  padding: 8px 0;
}
@container (max-width:440px) {
  .device-head {
    display: flex;
    align-items: flex-start;
    flex-direction: column;
  }
  .device-actions .n-button {
    min-width: 44px;
    padding-inline: 7px;
  }
  .visit summary {
    grid-template-columns: 1fr auto 16px;
    min-height: 44px;
  }
  .visit .client {
    grid-column: 1/3;
  }
  .visit svg {
    grid-column: 3;
    grid-row: 1/4;
  }
  .visit .ip {
    grid-column: 1/3;
  }
}
</style>
