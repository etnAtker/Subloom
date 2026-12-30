import { useConfirm } from "../../composables/useConfirm";
import { useStore } from "../../stores/store";
import type { Named } from "../../api/models";

export type ShareItem = Named & { kind: string };
export type Grant = ShareItem & {
  incoming: boolean;
  automatic: boolean;
  person: string;
  userId: string;
  related: ShareItem[];
  created: string;
};

export function useSharing(load: () => Promise<void>) {
  const s = useStore();
  const confirm = useConfirm();
  function revoke(
    keys: {
      resourceId: string;
      userId: string;
      created: string;
      automatic: boolean;
    }[],
    label: string,
  ) {
    return s.run(
      async () => {
        const result = await s.api("sharing/revoke?preview=true", keys);
        if (
          !(await confirm(
            `撤销${label}？共收回 ${result.grants} 项授权，吊销 ${result.links} 条共享链接。将清理 ${result.profiles} 份配置中的失效引用，重新发布失败的配置将取消发布。`,
          ))
        )
          return;
        await s.api("sharing/revoke", keys);
        await load();
      },
      "",
      "sharing-change",
    );
  }
  function promote(id: string, userId: string, created: string) {
    return s.run(
      async () => {
        await s.api("sharing/promote", { resourceId: id, userId, created });
        await load();
      },
      "已转为手动授权",
      "sharing-change",
    );
  }
  return { revoke, promote };
}
