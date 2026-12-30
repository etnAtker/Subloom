<script setup lang="ts">
import RefreshHeader from "../../components/RefreshHeader.vue";
import { ref } from "vue";
import { NTag, NButton, NInput, NInputNumber } from "naive-ui";
import { useStore } from "../../stores/store";
import type { Types } from "../../api/models";
import { useConfirm } from "../../composables/useConfirm";
import MirrorManager from "./MirrorManager.vue";
const confirmAction = useConfirm();
const s = useStore(),
  policy = ref<Types["Retention"]>();
const agentName = ref(""),
  token = ref(""),
  result = ref("");
const labels = {
  revisions: "发布版本",
  builds: "成功成品",
  sources: "来源快照",
  rulesets: "规则快照",
  days: "日志天数",
};
async function load() {
  [policy.value] = await Promise.all([
    s.api("maintenance/retention"),
    s.loadAgents(),
    s.loadMirrors(),
  ]);
}
async function manage(id: string, action: string) {
  if (
    ["rotate", "disable"].includes(action) &&
    !(await confirmAction("该出口会断开，已分配的任务不会回退直连。继续？"))
  )
    return;
  const response = await s.api(
    "agents" + (id ? "/" + id + "/" + action : ""),
    id ? {} : { name: agentName.value },
  );
  token.value = response.token || "";
  agentName.value = "";
  await s.loadAgents();
}
async function maintenance(action: string) {
  if (
    action === "cleanup" &&
    !(await confirmAction("永久清理超过保留期限的历史数据？"))
  )
    return;
  const data = await s.api(
    "maintenance/" + action,
    action === "retention" ? policy.value : {},
    action === "retention" ? "PUT" : "POST",
  );
  result.value =
    action === "cleanup"
      ? "已清理 " + data + " 条记录"
      : action === "backup"
        ? "已备份至数据目录 backups/" + data
        : "设置已保存";
}
</script>
<template>
  <RefreshHeader title="系统" :load="load" />
  <section class="card">
    <h2>订阅拉取出口</h2>
    <form class="row" @submit.prevent="s.run(() => manage('', ''))">
      <label
        >名称<n-input
          v-model:value.trim="agentName"
          :input-props="{ required: true }" /></label
      ><n-button attr-type="submit" type="primary">创建 Agent</n-button>
    </form>
    <label v-if="token"
      >Agent Token 仅显示本次<n-input
        readonly
        :value="token"
        @focus="($event.target as HTMLInputElement).select()"
    /></label>
    <article v-for="a in s.agents" :key="a.id" class="agent-entry">
      <div class="record-heading">
        <b>{{ a.name }}</b>
        <n-tag
          size="small"
          :type="!a.enabled ? 'default' : a.online ? 'success' : 'warning'"
          >{{
            !a.enabled
              ? "已禁用"
              : a.online
                ? "在线 · " + a.latency + " ms"
                : "离线"
          }}</n-tag
        >
        <span class="muted">{{ a.version }}</span>
      </div>
      <div class="row-actions">
        <n-button
          secondary
          size="small"
          :disabled="!a.online"
          @click="s.run(() => manage(a.id, 'ping'), '连接正常')"
        >
          测试连接
        </n-button>
        <n-button
          size="small"
          quaternary
          @click="s.run(() => manage(a.id, 'rotate'))"
          >轮换凭据</n-button
        >
        <n-button
          size="small"
          quaternary
          :type="a.enabled ? 'error' : 'primary'"
          @click="s.run(() => manage(a.id, a.enabled ? 'disable' : 'enable'))"
        >
          {{ a.enabled ? "禁用" : "启用" }}
        </n-button>
      </div>
    </article>
  </section>
  <MirrorManager />
  <form
    v-if="policy"
    class="card"
    @submit.prevent="s.run(() => maintenance('retention'))"
  >
    <div class="row spread">
      <h2>数据保留</h2>
      <small>0 表示永久保留</small>
    </div>
    <div class="policy-fields">
      <label v-for="(label, k) in labels" :key="k"
        >{{ label
        }}<n-input-number
          :value="Number(policy[k])"
          :min="0"
          :precision="0"
          @update:value="
            (value) => {
              if (value !== null) policy![k] = value;
            }
          "
      /></label>
    </div>
    <div class="row">
      <n-button attr-type="submit" type="primary">保存设置</n-button
      ><n-button @click="s.run(() => maintenance('backup'))">
        备份数据库
      </n-button>
      <n-button
        type="error"
        secondary
        @click="s.run(() => maintenance('cleanup'))"
      >
        立即清理
      </n-button>
    </div>
    <p v-if="result">{{ result }}</p>
  </form>
</template>
<style scoped>
.policy-fields {
  display: grid;
  gap: 12px;
  grid-template-columns: repeat(auto-fit, minmax(min(150px, 100%), 1fr));
}
.agent-entry {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}
</style>
