export interface Mod {
  id: string; title: string; description: string; paths: string[];
  sources: string[]; cover: string | null; enabled: boolean; copies: number;
}
export interface HistoryEntry {
  id: string; title: string; path: string; source: string;
  workshopId: string | null; missingSince: string; outcome: string | null;
}
export interface Scan {
  game: string; settings: string; mods: Mod[]; errors: string[]; history: HistoryEntry[];
}
type Response = {
  request?: number;
  event?: string;
  maximized?: boolean;
  scan?: Scan | null;
  cover?: string | null;
  subscriptions?: Record<string, boolean>;
  results?: string[];
  error?: string;
};

const webview = (window as Window & {
  chrome?: {
    webview?: {
      postMessage(data: unknown): void;
      addEventListener(name: 'message', listener: (event: MessageEvent<Response>) => void): void;
    };
  };
}).chrome?.webview;

let requestId = 0;
const pending = new Map<number, { resolve(response: Response): void; reject(error: Error): void }>();
const windowStateListeners = new Set<(maximized: boolean) => void>();

webview?.addEventListener('message', ({ data }) => {
  if (data.event === 'windowState' && typeof data.maximized === 'boolean') {
    for (const listener of windowStateListeners) listener(data.maximized);
    return;
  }
  if (typeof data.request !== 'number') return;
  const request = pending.get(data.request);
  if (!request) return;
  pending.delete(data.request);
  if (data.error) request.reject(new Error(data.error));
  else request.resolve(data);
});

export function call(action: string, input: object = {}): Promise<Response> {
  if (!webview) return Promise.reject(new Error('请从桌面应用打开管理器。'));
  const request = ++requestId;
  return new Promise((resolve, reject) => {
    pending.set(request, { resolve, reject });
    webview.postMessage({ action, request, ...input });
  });
}

export function onWindowState(listener: (maximized: boolean) => void): () => void {
  windowStateListeners.add(listener);
  return () => windowStateListeners.delete(listener);
}

export function windowAction(op: 'drag' | 'minimize' | 'maximize' | 'close') {
  call('window', { op }).catch(() => {});
}

export function syncDirty(dirty: boolean) {
  call('setDirty', { dirty }).catch(() => {});
}

const coverCache = new Map<string, string | null>();
const coverInflight = new Map<string, Promise<string | null>>();

export function clearCoverCache() {
  coverCache.clear();
  coverInflight.clear();
}

export function loadCover(id: string, thumbnail: boolean): Promise<string | null> {
  const key = `${thumbnail ? 't' : 'f'}:${id}`;
  if (coverCache.has(key)) return Promise.resolve(coverCache.get(key) ?? null);
  const existing = coverInflight.get(key);
  if (existing) return existing;

  const task = call('cover', { id, thumbnail })
    .then(result => {
      const value = result.cover ?? null;
      coverCache.set(key, value);
      return value;
    })
    .catch(() => null)
    .finally(() => { coverInflight.delete(key); });

  coverInflight.set(key, task);
  return task;
}
