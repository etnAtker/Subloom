import { onMounted, ref } from "vue";
import { useMessage } from "naive-ui";
import { useStore } from "../../stores/store";
import { useConfirm } from "../../composables/useConfirm";
export function useSubscriptionLinks(id: string) {
  const s = useStore(),
    confirmAction = useConfirm(),
    message = useMessage();
  const note = ref(""),
    logId = ref("");
  const visible = ref<{ id: string; url: string }>();
  const links = ref<{ id: string; note: string; revoked: boolean }[]>([]);
  async function loadLinks() {
    links.value = await s.api("profiles/" + id + "/tokens");
    links.value.sort((a, b) => Number(a.revoked) - Number(b.revoked));
  }
  onMounted(() => s.run(loadLinks, "", "links-" + id));
  async function create() {
    await s.api("profiles/" + id + "/tokens", { note: note.value });
    note.value = "";
    await loadLinks();
  }
  async function link(id: string, copy = false) {
    const url = location.origin + (await s.api("tokens/" + id));
    if (copy) {
      try {
        await navigator.clipboard.writeText(url);
        message.success("链接已复制");
        return;
      } catch {
        message.warning("请手动复制链接");
      }
    }
    visible.value = { id, url };
  }
  async function more(action: string, id: string, label: string) {
    if (action === "view") {
      if (visible.value?.id === id) visible.value = undefined;
      else await link(id);
      return;
    }
    if (
      !(await confirmAction(
        "永久吊销「" + label + "」的订阅链接？使用该链接的设备将无法再更新。",
      ))
    )
      return;
    await s.api("tokens/" + id, undefined, "DELETE");
    if (visible.value?.id === id) visible.value = undefined;
    await loadLinks();
  }
  async function deleteRevoked(id: string, note: string) {
    if (
      !(await confirmAction(
        "删除「" +
          (note || "未备注") +
          "」的已吊销链接及全部访问记录？此操作无法撤销。",
      ))
    )
      return;
    await s.api("tokens/" + id + "/purge", undefined, "DELETE");
    if (logId.value === id) logId.value = "";
    links.value = links.value.filter((item) => item.id !== id);
    message.success("链接及访问记录已删除");
  }
  return { note, logId, visible, links, create, link, more, deleteRevoked };
}
