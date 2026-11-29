<script setup lang="ts">
import { computed, nextTick, onMounted, ref, watch } from 'vue';
import { call, type Mod, type Scan } from './bridge';
import ModPane from './ModPane.vue';

type State = { order: string[]; enabled: string[] };
const catalog = ref<Scan>();
const work = ref<State>({order: [], enabled: []});
const saved = ref<State>({order: [], enabled: []});
const past = ref<State[]>([]);
const future = ref<State[]>([]);
const filter = ref('');
const locate = ref('');
const selected = ref(new Set<string>());
const anchor = ref('');
const busy = ref(false);
const message = ref('');
const error = ref('');
const dialogElement = ref<HTMLElement>();
const dialog = ref<'diff' | 'details' | 'errors'>();
const detail = ref<string>();
const image = ref<string | null>();
const drag = ref(false);
const activePane = ref<InstanceType<typeof ModPane>>();
const inactivePane = ref<InstanceType<typeof ModPane>>();
const jump = ref<number>();
const mods = computed(() => new Map(catalog.value?.mods.map(mod => [mod.id, mod])));
const enabled = computed(() => new Set(work.value.enabled));
const active = computed(() => work.value.order.filter(id => enabled.value.has(id)));
const positions = computed(() => new Map(active.value.map((id, i) => [id, i + 1])));
const filtered = computed(() => filter.value.trim().length > 0);
const dirty = computed(() => JSON.stringify(work.value) !== JSON.stringify(saved.value));
const fullRows = computed(() => work.value.order.map(id => mods.value.get(id)).filter((m): m is Mod => !!m));
const rows = computed(() => {
  const q = filter.value.trim().toLowerCase();
  return fullRows.value.filter(m => !q || [m.title, m.id, ...m.sources].some(text => text.toLowerCase().includes(q)));
});
const on = computed(() => rows.value.filter(m => enabled.value.has(m.id)));
const off = computed(() => rows.value.filter(m => !enabled.value.has(m.id)));
const summary = computed(() => {
  const before = saved.value.order.filter(id => saved.value.enabled.includes(id));
  const after = active.value;
  return {
    before, after, added: after.filter(id => !before.includes(id)), removed: before.filter(id => !after.includes(id)),
    moved: after.filter(id => before.includes(id) && before.indexOf(id) !== after.indexOf(id)),
  };
});
const title = (id: string) => mods.value.get(id)?.title ?? id;
const info = computed(() => detail.value ? mods.value.get(detail.value) : undefined);

async function load(action: 'scan' | 'choose' | 'apply', input: object = {}) {
  if (busy.value) return;
  busy.value = true;
  error.value = '';
  try {
    const response = await call(action, input);
    if (!response.scan) return;
    catalog.value = response.scan;
    const next = {order: response.scan.mods.map(m => m.id), enabled: response.scan.mods.filter(m => m.enabled).map(m => m.id)};
    work.value = saved.value = next;
    selected.value = new Set();
    anchor.value = '';
    past.value = [];
    future.value = [];
    if (action === 'apply') { dialog.value = undefined; message.value = '已应用到游戏'; }
    else message.value = '';
  } catch (cause) { error.value = (cause as Error).message; }
  finally { busy.value = false; }
}
onMounted(() => load('scan'));

function commit(order: string[], keys: Set<string>) {
  const next = {order, enabled: order.filter(id => keys.has(id))};
  if (JSON.stringify(next) === JSON.stringify(work.value)) return;
  past.value.push(work.value);
  work.value = next;
  future.value = [];
  message.value = '';
}
function undo() {
  if (busy.value || !past.value.length) return;
  future.value.push(work.value); work.value = past.value.pop()!;
}
function redo() {
  if (busy.value || !future.value.length) return;
  past.value.push(work.value); work.value = future.value.pop()!;
}
function select(id: string, event: MouseEvent) {
  if (busy.value) return;
  const visible = (enabled.value.has(id) ? on : off).value.map(m => m.id);
  const start = visible.indexOf(anchor.value);
  const end = visible.indexOf(id);
  const next = new Set(event.ctrlKey ? selected.value : []);
  if (event.shiftKey && start >= 0)
    for (const token of visible.slice(Math.min(start, end), Math.max(start, end) + 1)) next.add(token);
  else {
    if (next.has(id)) next.delete(id); else next.add(id);
    anchor.value = id;
  }
  selected.value = next;
}
function toggle(ids: string[], value: boolean) {
  const keys = new Set(enabled.value);
  for (const id of ids) if (value) keys.add(id); else keys.delete(id);
  commit(work.value.order, keys);
}
function move(ids: Set<string>, value: boolean, before?: string) {
  drag.value = false;
  if (filtered.value || !ids.size) return;
  const order = work.value.order.filter(id => !ids.has(id));
  const moving = work.value.order.filter(id => ids.has(id));
  const keys = new Set(enabled.value);
  for (const id of moving) if (value) keys.add(id); else keys.delete(id);
  const last = order.findLastIndex(id => keys.has(id) === value);
  const insertion = before ? order.indexOf(before) : last < 0 ? order.length : last + 1;
  order.splice(insertion, 0, ...moving);
  commit(order, keys);
}
function startDrag(id: string, event: DragEvent) {
  if (!selected.value.has(id)) selected.value = new Set([id]);
  anchor.value = id;
  event.dataTransfer?.setData('text/plain', selected.value.size + ' 项 MOD');
  if (event.dataTransfer) event.dataTransfer.effectAllowed = 'move';
  drag.value = true;
}
function moveSelected() {
  const moving = new Set(active.value.filter(id => selected.value.has(id)));
  if (!moving.size || jump.value === undefined) return;
  const others = active.value.filter(id => !moving.has(id));
  move(moving, true, others[Math.max(0, jump.value - 1)]);
}
async function inspect(id: string) {
  detail.value = id; dialog.value = 'details'; image.value = null;
  if (info.value?.cover === null) return;
  try {
    const result = await call('cover', {id});
    if (detail.value === id) image.value = result.cover ?? null;
  } catch (cause) { error.value = (cause as Error).message; }
}
async function find() {
  if (!locate.value.trim()) return;
  filter.value = '';
  const query = locate.value.trim().toLowerCase();
  const matches = fullRows.value.filter(m => m.title.toLowerCase().includes(query) || m.id.toLowerCase().includes(query));
  if (!matches.length) { message.value = '未找到匹配的 MOD'; return; }
  const index = matches.findIndex(m => m.id === anchor.value);
  const item = matches[(index + 1) % matches.length]!;
  selected.value = new Set([item.id]); anchor.value = item.id;
  await nextTick();
  if (enabled.value.has(item.id)) activePane.value?.show(on.value.findIndex(m => m.id === item.id));
  else inactivePane.value?.show(off.value.findIndex(m => m.id === item.id));
}
function keys(event: KeyboardEvent) {
  if (dialog.value && event.key === 'Escape') { if (!busy.value) dialog.value = undefined; return; }
  if (busy.value || dialog.value || event.target instanceof HTMLInputElement) return;
  if (event.ctrlKey && event.key.toLowerCase() === 'z') { event.preventDefault(); if (event.shiftKey) redo(); else undo(); }
  if (event.ctrlKey && event.key.toLowerCase() === 'a') {
    const scope = enabled.value.has(anchor.value) ? on.value : off.value;
    selected.value = new Set(scope.map(m => m.id)); event.preventDefault();
  }
}
watch(filter, () => { selected.value = new Set(); anchor.value = ''; });
watch(dialog, async value => { if (value) { await nextTick(); dialogElement.value?.focus(); } });
const selectedIds = computed(() => [...selected.value]);
const canOrder = computed(() => !busy.value && !filtered.value && active.value.some(id => selected.value.has(id)));
function moveEdge(top: boolean) {
  const moving = new Set(active.value.filter(id => selected.value.has(id)));
  move(moving, true, top ? active.value.find(id => !moving.has(id)) : undefined);
}
</script>

<template>
  <main @keydown="keys" tabindex="-1">
    <header class="mast"><div class="mark">◇</div><div><h1>模组管理器</h1><p>LIBRARY OF RUINA</p></div>
      <div class="installation"><span :title="catalog?.game">{{ catalog?.game || '尚未定位游戏目录' }}</span>
        <button :disabled="busy || dirty" @click="load('choose')">选择目录</button>
        <button :disabled="busy || dirty" @click="load('scan')">刷新</button>
      </div>
    </header>
    <div v-if="error" class="banner error" role="alert">{{ error }} <button @click="error = ''">关闭</button></div>
    <div class="tools">
      <input v-model="filter" aria-label="筛选模组" placeholder="筛选名称、包 ID 或来源">
      <form @submit.prevent="find"><input v-model="locate" aria-label="定位模组" placeholder="定位名称或包 ID"><button>下一个</button></form>
      <button v-if="catalog?.errors.length" class="issue" @click="dialog = 'errors'">扫描问题 {{ catalog.errors.length }}</button>
      <div class="spacer"></div><button :disabled="!past.length || busy" @click="undo">撤销</button><button :disabled="!future.length || busy" @click="redo">重做</button>
    </div>
    <div class="board">
      <ModPane v-for="state in [false, true]" :key="String(state)"
        :ref="(pane) => { if (state) activePane = pane as InstanceType<typeof ModPane>; else inactivePane = pane as InstanceType<typeof ModPane> }"
        :title="state ? '启用队列' : '停用列表'" :enabled="state" :rows="state ? on : off"
        :selected="selected" :positions="positions" :locked="busy" :dragging="drag" :filtered="filtered"
        @select="select" @toggle="id => !busy && toggle([id], !state)" @drag="startDrag" @end="drag = false" @move="(to, before) => move(selected, to, before)" @inspect="inspect"/>
    </div>
    <div class="actions">
      <span>{{ drag ? '正在移动 ' + selected.size + ' 项' : '已选 ' + selected.size + ' 项' }}</span>
      <button :disabled="!selected.size || busy" @click="toggle(selectedIds, true)">启用</button>
      <button :disabled="!selected.size || busy" @click="toggle(selectedIds, false)">停用</button>
      <button :disabled="!canOrder" @click="moveEdge(true)">置顶</button>
      <button :disabled="!canOrder" @click="moveEdge(false)">置底</button>
      <form @submit.prevent="moveSelected"><input v-model.number="jump" type="number" min="1" :max="active.length" aria-label="目标序号" placeholder="序号"><button :disabled="!canOrder || !jump">移动</button></form>
      <small v-if="filtered">筛选期间可启停，清除筛选后可拖动排序</small>
    </div>
    <footer>
      <div><strong>{{ active.length }} 项启用</strong><span v-if="dirty"> · 待应用 {{ summary.added.length }} 启用 / {{ summary.removed.length }} 停用 / {{ summary.moved.length }} 序号变化</span>
        <span v-else> · {{ busy ? '处理中…' : message || '与游戏配置一致' }}</span></div>
      <button v-if="dirty" :disabled="busy" @click="work = saved; past = []; future = []">放弃修改</button>
      <button class="gold" :disabled="!dirty || busy" @click="dialog = 'diff'">预览并应用</button>
    </footer>

    <Transition>
      <div v-if="dialog" class="veil" @click.self="!busy && (dialog = undefined)">
        <article ref="dialogElement" class="dialog" role="dialog" aria-modal="true" tabindex="-1" @keydown.esc="!busy && (dialog = undefined)">
          <header><h2>{{ dialog === 'diff' ? '应用加载顺序' : dialog === 'details' ? info?.title : '扫描问题' }}</h2><button :disabled="busy" @click="dialog = undefined">关闭</button></header>
          <div v-if="dialog === 'diff'" class="dialog-body">
            <p class="muted">启用 {{ summary.added.length }} 项 · 停用 {{ summary.removed.length }} 项 · {{ summary.moved.length }} 项序号变化</p>
            <div class="diff">
              <div><h3>游戏当前队列</h3><ol><li v-for="id in summary.before" :key="id" :class="{ changed: summary.removed.includes(id) || summary.moved.includes(id) }">{{ title(id) }}</li></ol></div>
              <div><h3>应用后的队列</h3><ol><li v-for="id in summary.after" :key="id" :class="{ changed: summary.added.includes(id) || summary.moved.includes(id) }">{{ title(id) }}</li></ol></div>
            </div>
          </div>
          <div v-if="dialog === 'details' && info" class="dialog-body details">
            <img v-if="image" :src="image" alt="MOD 封面"><code>{{ info.id }}</code>
            <p v-if="info.copies > 1" class="issue">同包 ID 的目录共享启停配置。游戏优先匹配扫描到的第一份。</p>
            <p v-if="!info.paths.length" class="issue">游戏配置中有此 MOD，但未找到安装目录。</p>
            <p class="description">{{ info.description || '没有填写介绍。' }}</p>
            <div v-for="(path, index) in info.paths" :key="path" class="path"><span>{{ info.sources[index] }}</span> {{ path }}</div>
          </div>
          <div v-if="dialog === 'errors'" class="dialog-body"><p v-for="item in catalog?.errors" :key="item">{{ item }}</p></div>
          <div v-if="dialog === 'diff'" class="dialog-footer"><span v-if="error" class="issue">{{ error }}</span><button class="gold" :disabled="busy" @click="load('apply', work)">{{ busy ? '正在应用…' : '应用到游戏' }}</button></div>
        </article>
      </div>
    </Transition>
  </main>
</template>
