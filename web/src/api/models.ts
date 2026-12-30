import type { components } from "./api";
export type Types = components["schemas"];
export type Draft = Types["Draft"] & {
  publishedRevisionId?: string | null;
  currentBuildId?: string | null;
  error?: string;
  diagnostic?: { code: string; message: string };
  pending?: boolean;
  unpublishedChanges?: boolean;
  blocked?: boolean;
};
export type ProfileItem = Omit<Draft, "document">;
export type Named = { id: string; name: string };
export type State = Types["StateItem"];
export type Agent = {
  id: string;
  name: string;
  enabled: boolean;
  online: boolean;
  latency?: number;
  version?: string;
};
export type Mirror = Types["MirrorInput"] & { id: string; count?: number };
