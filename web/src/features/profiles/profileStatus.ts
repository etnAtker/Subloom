import type { ProfileItem } from "../../api/models";
export function status(item: ProfileItem) {
  if (item.blocked) return "已暂停分发";
  if (item.pending) return "等待更新";
  if (item.error) return "更新失败";
  if (!item.currentBuildId) return "未发布";
  return item.unpublishedChanges ? "有未发布修改" : "已发布";
}
