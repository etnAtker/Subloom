import { useDialog } from "naive-ui";
export function useConfirm() {
  const dialog = useDialog();
  return (content: string) =>
    new Promise<boolean>((resolve) => {
      dialog.warning({
        title: "确认操作",
        content,
        positiveText: "确认",
        negativeText: "取消",
        onPositiveClick: () => resolve(true),
        onAfterLeave: () => resolve(false),
      });
    });
}
