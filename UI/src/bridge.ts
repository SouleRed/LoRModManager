export interface Mod {
  id: string; title: string; description: string; paths: string[];
  sources: string[]; cover: string | null; enabled: boolean; copies: number;
}
export interface Scan { game: string; settings: string; mods: Mod[]; errors: string[] }
type Response = { request: number; scan?: Scan | null; cover?: string | null; error?: string };
const webview = (window as Window & { chrome?: { webview?: {
  postMessage(data: unknown): void;
  addEventListener(name: 'message', listener: (event: MessageEvent<Response>) => void): void;
} } }).chrome?.webview;
let requestId = 0;
const pending = new Map<number, { resolve(response: Response): void; reject(error: Error): void }>();
webview?.addEventListener('message', ({data}) => {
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
    pending.set(request, {resolve, reject});
    webview.postMessage({action, request, ...input});
  });
}
