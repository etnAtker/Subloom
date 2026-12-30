<script setup lang="ts">
import { NEmpty, NButton, NTag } from "naive-ui";
import { ref } from "vue";
import DistributionDrawer from "../distribution/DistributionDrawer.vue";
import { Plus, Link2 } from "lucide-vue-next";
import { useStore } from "../../stores/store";
import type { ProfileItem } from "../../api/models";
import { useConfirm } from "../../composables/useConfirm";
import { status } from "./profileStatus";
const s = useStore();
const shared = ref<(typeof s.shared)[number]>();
const confirmAction = useConfirm();
const emit = defineEmits<{
  create: [];
  open: [item: ProfileItem];
  distribute: [item: ProfileItem];
}>();
async function removeProfile(item: ProfileItem) {
  const warning = item.publishedRevisionId ? "所有订阅链接将立即失效。" : "";
  if (!(await confirmAction("删除配置「" + item.name + "」？" + warning)))
    return;
  await s.api("profiles/" + item.id, undefined, "DELETE");
  await s.loadProfiles();
}
</script>
<template>
  <div class="row spread">
    <b
      >{{ s.profiles.length }} 个自有配置<span v-if="s.shared.length">
        · {{ s.shared.length }} 个共享配置</span
      ></b
    >
    <n-button type="primary" @click="emit('create')"><Plus />新建配置</n-button>
  </div>
  <n-empty
    v-if="!s.profiles.length && !s.shared.length"
    description="还没有配置"
  />
  <section v-if="s.profiles.length" class="profile-list">
    <article v-for="item in s.profiles" :key="item.id!" class="profile-entry">
      <div class="profile-summary">
        <n-button text class="profile-link" @click="emit('open', item)">{{
          item.name
        }}</n-button>
        <n-tag
          size="small"
          :bordered="false"
          :type="
            item.blocked || item.error
              ? 'error'
              : item.unpublishedChanges || item.pending
                ? 'warning'
                : item.currentBuildId
                  ? 'success'
                  : 'default'
          "
          >{{ status(item) }}</n-tag
        >
        <small v-if="item.error" class="error">{{ item.error }}</small>
      </div>
      <div class="profile-tools">
        <n-button size="small" secondary @click="emit('open', item)"
          >编辑</n-button
        >
        <n-button
          v-if="item.publishedRevisionId"
          size="small"
          type="primary"
          secondary
          @click="emit('distribute', item)"
          >分发</n-button
        >
        <n-button
          type="error"
          quaternary
          @click="s.run(() => removeProfile(item))"
          >删除</n-button
        >
      </div>
    </article>
  </section>
  <DistributionDrawer
    v-if="shared"
    :id="shared.id"
    shared
    :name="shared.name"
    :blocked="shared.blocked"
    :missing="shared.missing"
    @close="shared = undefined"
  />
  <section v-if="s.shared.length" class="profile-list">
    <h2 class="shared-title">共享给我</h2>
    <div v-for="item in s.shared" :key="item.id!" class="profile-entry">
      <div class="profile-summary">
        <b>{{ item.name }}</b><span class="muted"
          >来自 {{ item.sharedBy }}</span
        >
        <n-tag
          v-if="item.missing || item.blocked"
          size="small"
          type="warning"
          :bordered="false"
          >{{ item.missing ? "缺少依赖授权" : "已暂停分发" }}</n-tag
        >
      </div>
      <div class="profile-tools">
        <n-button size="small" type="primary" secondary @click="shared = item"
          ><Link2 />订阅链接</n-button
        >
        <n-button
          :disabled="item.missing"
          @click="
            s.run(async () => {
              await s.api('profiles/' + item.id + '/copy', {});
              await s.loadProfiles();
            }, '已创建私有草稿')
          "
        >
          复制为副本
        </n-button>
      </div>
    </div>
  </section>
</template>
