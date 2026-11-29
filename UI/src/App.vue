<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, onMounted, ref, watch } from 'vue';
import { call, clearCoverCache, onWindowState, syncDirty, windowAction, type HistoryEntry, type Mod, type Scan } from './bridge';
import ModPane from './ModPane.vue';
import InspectorPane from './InspectorPane.vue';
import RemovalDialog from './RemovalDialog.vue';
import Icon from './Icon.vue';

type State = { order: string[]; enabled: string[] };

const catalog = ref<Scan>();
const work = ref<State>({ order: [], enabled: [] });
const saved = ref<State>({ order: [], enabled: [] });
const past = ref<State[]>([]);
const future = ref<State[]>([]);

const search = ref('');
const searchMode = ref<'filter' | 'locate'>('filter');
const searchInput = ref<HTMLInputElement>();
const tab = ref<'all' | 'enabled' | 'missing' | 'history'>('all');

const historyDetail = ref<HistoryEntry>();
const selectedHistory = ref(new Set<string>());
const historyAnchor = ref('');
const detailOpen = ref(false);
const outcomes = ref<string[]>([]);
const removeId = ref<string>();
const selected = ref(new Set<string>());
const anchor = ref('');
const busy = ref(false);
const message = ref('');
const error = ref('');
const maximized = ref(false);

const dialogElement = ref<HTMLElement>();
const dialog = ref<'diff' | 'errors' | 'remove' | 'results'>();
const reviewing = ref(false);
const detail = ref<string>();
const pane = ref<InstanceType<typeof ModPane>>();
const jump = ref<number>();

const mods = computed(() => new Map(catalog.value?.mods.map(mod => [mod.id, mod])));
const enabled = computed(() => new Set(work.value.enabled));
const active = computed(() => work.value.order.filter(id => enabled.value.has(id)));
const positions = computed(() => new Map(work.value.order.map((id, i) => [id, i + 1])));
const filterText = computed(() => (searchMode.value === 'filter' ? search.value.trim() : ''));
const filtered = computed(() => filterText.value.length > 0 || tab.value !== 'all');

function sameArray(a: string[], b: string[]): boolean {
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) if (a[i] !== b[i]) return false;
  return true;
}

const sameState = (a: State, b: State) => sameArray(a.order, b.order) && sameArray(a.enabled, b.enabled);
const dirty = computed(() => !sameState(work.value, saved.value));
const fullRows = computed(() => work.value.order.map(id => mods.value.get(id)).filter((m): m is Mod => !!m));
const missingCount = computed(() => fullRows.value.filter(mod => !mod.paths.length).length);

function matches(...fields: string[]) {
  const query = filterText.value.toLowerCase();
  return !query || fields.some(field => field.toLowerCase().includes(query));
}

const historyRows = computed(() =>
  (catalog.value?.history ?? []).filter(entry => matches(entry.title, entry.id, entry.source)));

const rows = computed(() => fullRows.value.filter(mod =>
  (tab.value !== 'enabled' || enabled.value.has(mod.id)) &&
  (tab.value !== 'missing' || !mod.paths.length) &&
  matches(mod.title, mod.id, ...mod.sources)));

const summary = computed(() => {
  const savedEnabledSet = new Set(saved.value.enabled);
  const workOrderIndex = new Map(work.value.order.map((id, i) => [id, i]));
  const savedOrderIndex = new Map(saved.value.order.map((id, i) => [id, i]));

  const before = saved.value.order.filter(id => savedEnabledSet.has(id));
  const after = active.value;
  const beforeIndex = new Map(before.map((id, i) => [id, i]));
  const afterIndex = new Map(after.map((id, i) => [id, i]));

  const added = after.filter(id => !beforeIndex.has(id));
  const removed = before.filter(id => !afterIndex.has(id));
  const moved = after.filter(id => {
    const prev = beforeIndex.get(id);
    return prev !== undefined && prev !== afterIndex.get(id);
  });

  let reordered = 0;
  for (const [id, idx] of workOrderIndex) if (savedOrderIndex.get(id) !== idx) reordered++;

  return {
    before,
    after,
    cleared: saved.value.order.filter(id => !workOrderIndex.has(id)),
    reordered,
    added,
    removed,
    moved,
    addedSet: new Set(added),
    removedSet: new Set(removed),
    movedSet: new Set(moved),
  };
});

const title = (id: string) => mods.value.get(id)?.title ?? id;
const removal = computed(() => (removeId.value ? mods.value.get(removeId.value) : undefined));
const info = computed(() => (detail.value && work.value.order.includes(detail.value) ? mods.value.get(detail.value) : undefined));

const selectedIds = computed(() => [...selected.value]);
const canOrder = computed(() => !busy.value && !filtered.value && selected.value.size > 0);
const canEnableSelected = computed(() =>
  selectedIds.value.some(id => !enabled.value.has(id) && (mods.value.get(id)?.paths.length ?? 0) > 0));
const canDisableSelected = computed(() => selectedIds.value.some(id => enabled.value.has(id)));
const dialogClass = computed(() => ({
  'dialog-wide': dialog.value === 'diff',
  'dialog-medium': dialog.value === 'remove' || dialog.value === 'results' || dialog.value === 'errors',
  'dialog-danger': dialog.value === 'remove',
}));
const beforePositions = computed(() => new Map(summary.value.before.map((id, i) => [id, i + 1])));
const afterPositions = computed(() => new Map(summary.value.after.map((id, i) => [id, i + 1])));

let stopWindowListener: (() => void) | undefined;

async function load(action: 'scan' | 'choose' | 'apply' | 'remove' | 'forget', input: object = {}) {
  if (busy.value) return;
  busy.value = true;
  error.value = '';
  try {
    const response = await call(action, input);
    if (!response.scan) return;
    clearCoverCache();
    catalog.value = response.scan;
    const next = {
      order: response.scan.mods.map(m => m.id),
      enabled: response.scan.mods.filter(m => m.enabled).map(m => m.id),
    };
    work.value = saved.value = next;
    selected.value = new Set();
    anchor.value = '';
    detail.value = undefined;
    historyDetail.value = undefined;
    selectedHistory.value = new Set();
    historyAnchor.value = '';
    past.value = [];
    future.value = [];
    reviewing.value = false;
    if (action === 'apply') {
      dialog.value = undefined;
      message.value = '已应用加载顺序到游戏配置';
    } else if (action === 'remove') {
      outcomes.value = response.results ?? [];
      dialog.value = 'results';
      message.value = '已刷新本机模组列表';
    } else if (action === 'forget') {
      message.value = '已清除所选卸载历史';
    } else {
      message.value = '';
    }
  } catch (cause) {
    error.value = (cause as Error).message;
  } finally {
    busy.value = false;
  }
}

onMounted(() => {
  stopWindowListener = onWindowState(value => { maximized.value = value; });
  load('scan');
});
onBeforeUnmount(() => stopWindowListener?.());

function commit(order: string[], keys: Set<string>) {
  const next = { order, enabled: order.filter(id => keys.has(id)) };
  if (sameState(next, work.value)) return;
  past.value.push(work.value);
  work.value = next;
  future.value = [];
  message.value = '';
}

function undo() {
  if (busy.value || !past.value.length) return;
  future.value.push(work.value);
  work.value = past.value.pop()!;
}

function redo() {
  if (busy.value || !future.value.length) return;
  past.value.push(work.value);
  work.value = future.value.pop()!;
}

function select(id: string, event: MouseEvent) {
  if (busy.value) return;
  detail.value = id;
  reviewing.value = false;
  const visible = rows.value.map(m => m.id);
  const start = visible.indexOf(anchor.value);
  const end = visible.indexOf(id);
  const next = new Set(event.ctrlKey ? selected.value : []);
  if (event.shiftKey && start >= 0) {
    for (const token of visible.slice(Math.min(start, end), Math.max(start, end) + 1)) next.add(token);
  } else {
    if (next.has(id)) next.delete(id);
    else next.add(id);
    anchor.value = id;
  }
  selected.value = next;
}

function selectHistory(entry: HistoryEntry, event: MouseEvent) {
  if (busy.value) return;
  historyDetail.value = entry;
  const visible = historyRows.value.map(item => item.path);
  const start = visible.indexOf(historyAnchor.value);
  const end = visible.indexOf(entry.path);
  const next = new Set(event.ctrlKey ? selectedHistory.value : []);
  if (event.shiftKey && start >= 0) {
    for (const token of visible.slice(Math.min(start, end), Math.max(start, end) + 1)) next.add(token);
  } else {
    if (next.has(entry.path)) next.delete(entry.path);
    else next.add(entry.path);
    historyAnchor.value = entry.path;
  }
  selectedHistory.value = next;
}

function forgetHistory(paths: string[]) {
  if (busy.value || dirty.value || !paths.length) return;
  load('forget', { paths });
}

function toggle(ids: string[], value: boolean) {
  if (busy.value) return;
  const keys = new Set(enabled.value);
  for (const id of ids) {
    if (!value) keys.delete(id);
    else if (mods.value.get(id)?.paths.length) keys.add(id);
  }
  commit(work.value.order, keys);
}

function toggleRow(id: string) {
  detail.value = id;
  toggle([id], !enabled.value.has(id));
}

function move(ids: Set<string>, before?: string) {
  if (busy.value || filtered.value || !ids.size) return;
  const order = work.value.order.filter(id => !ids.has(id));
  const moving = work.value.order.filter(id => ids.has(id));
  order.splice(before ? order.indexOf(before) : order.length, 0, ...moving);
  commit(order, enabled.value);
}

function moveSelected() {
  if (!selected.value.size || !Number.isInteger(jump.value) || !jump.value || jump.value < 1) return;
  const remaining = work.value.order.filter(id => !selected.value.has(id));
  move(selected.value, remaining[jump.value - 1]);
  jump.value = undefined;
}

function moveEdge(top: boolean) {
  move(selected.value, top ? work.value.order.find(id => !selected.value.has(id)) : undefined);
}

function clearRecord(id: string) {
  if (busy.value || mods.value.get(id)?.paths.length !== 0) return;
  const keys = new Set(enabled.value);
  keys.delete(id);
  commit(work.value.order.filter(token => token !== id), keys);
  selected.value.delete(id);
}

async function locateNext() {
  if (!search.value.trim()) return;
  tab.value = 'all';
  await nextTick();
  const query = search.value.trim().toLowerCase();
  const matchesList = fullRows.value.filter(m => m.title.toLowerCase().includes(query) || m.id.toLowerCase().includes(query));
  if (!matchesList.length) {
    message.value = '未找到匹配的 MOD';
    return;
  }
  const index = matchesList.findIndex(m => m.id === anchor.value);
  const item = matchesList[(index + 1) % matchesList.length]!;
  selected.value = new Set([item.id]);
  anchor.value = detail.value = item.id;
  reviewing.value = false;
  await nextTick();
  pane.value?.show(rows.value.findIndex(m => m.id === item.id));
}

function startRemoval() {
  if (!info.value || dirty.value) return;
  removeId.value = info.value.id;
  dialog.value = 'remove';
}

function beginReview() {
  if (!dirty.value || busy.value) return;
  reviewing.value = true;
  detailOpen.value = true;
}

function discardChanges() {
  work.value = saved.value;
  past.value = [];
  future.value = [];
  reviewing.value = false;
  message.value = '';
}

async function openFolder(path: string) {
  try { await call('openPath', { path }); }
  catch (cause) { error.value = (cause as Error).message; }
}

async function openWorkshop(workshopId: string) {
  try { await call('openWorkshop', { id: workshopId }); }
  catch (cause) { error.value = (cause as Error).message; }
}

async function launchGame() {
  if (busy.value || dirty.value || !catalog.value?.game) return;
  error.value = '';
  try {
    await call('launch');
    message.value = '已唤起《废墟图书馆》（MOD 模式）';
  } catch (cause) {
    error.value = (cause as Error).message;
  }
}

function onTitlebarMouseDown(event: MouseEvent) {
  if (event.button !== 0 || (event.target as HTMLElement).closest('button, input')) return;
  windowAction('drag');
}

function keys(event: KeyboardEvent) {
  if (event.ctrlKey && event.key.toLowerCase() === 'f') {
    event.preventDefault();
    searchInput.value?.focus();
    searchInput.value?.select();
    return;
  }
  if (event.key === 'Escape' && !busy.value) {
    if (dialog.value) { dialog.value = undefined; return; }
    if (reviewing.value) { reviewing.value = false; return; }
    if (detailOpen.value) { detailOpen.value = false; return; }
    if (tab.value === 'history' && selectedHistory.value.size > 0) { selectedHistory.value = new Set(); return; }
    if (selected.value.size > 0) { selected.value = new Set(); return; }
  }
  if (busy.value || dialog.value || event.target instanceof HTMLInputElement) return;
  if (event.ctrlKey && event.key.toLowerCase() === 'z') {
    event.preventDefault();
    if (event.shiftKey) redo();
    else undo();
  }
  if (event.ctrlKey && event.key.toLowerCase() === 'a') {
    if (tab.value === 'history') selectedHistory.value = new Set(historyRows.value.map(item => item.path));
    else selected.value = new Set(rows.value.map(m => m.id));
    event.preventDefault();
  }
  if (event.key === 'Delete' && tab.value === 'history' && selectedHistory.value.size > 0 && !dirty.value) {
    event.preventDefault();
    forgetHistory([...selectedHistory.value]);
  }
}

watch([filterText, tab], () => {
  selected.value = new Set();
  anchor.value = '';
  detail.value = undefined;
  historyDetail.value = undefined;
  selectedHistory.value = new Set();
  historyAnchor.value = '';
});
watch(work, () => { reviewing.value = false; }, { flush: 'sync' });
watch(dirty, value => syncDirty(value), { immediate: true });
watch(dialog, async value => { if (value) { await nextTick(); dialogElement.value?.focus(); } });
</script>

<template>
  <div class="shell" @keydown="keys" tabindex="-1">
    <div class="ambient-glow" aria-hidden="true"></div>

    <!-- Integrated Titlebar -->
    <header class="titlebar" @mousedown="onTitlebarMouseDown" @dblclick="windowAction('maximize')">
      <div class="brand">
        <div class="emblem" aria-hidden="true"></div>
        <div class="brand-title">
          <span class="brand-game">Library of Ruina</span>
          <span class="brand-sep">/</span>
          <span class="brand-app">模组管理器</span>
        </div>
      </div>

      <div class="drag-spacer"></div>

      <div class="titlebar-actions">
        <button
          class="game-chip"
          :disabled="busy || dirty"
          :title="dirty ? '请先应用或放弃当前修改后再切换游戏目录' : (catalog?.game ? `当前游戏目录：${catalog.game}（点击更改）` : '选择废墟图书馆安装目录')"
          @click="load('choose')"
        >
          <Icon name="folder" :size="13" />
          <span class="chip-text">{{ catalog?.game || '尚未定位游戏目录' }}</span>
        </button>

        <button
          class="btn-ghost btn-icon"
          :disabled="busy || dirty"
          :title="dirty ? '请先应用或放弃当前修改后再重新扫描' : '重新扫描本机 MOD'"
          aria-label="刷新"
          @click="load('scan')"
        >
          <Icon name="refresh" :size="14" />
        </button>

        <button v-if="catalog?.errors.length" class="issue-chip" @click="dialog = 'errors'">
          扫描问题 {{ catalog.errors.length }}
        </button>

        <div class="caption-controls">
          <button class="caption-btn" aria-label="最小化" @click="windowAction('minimize')"><Icon name="minimize" :size="10" /></button>
          <button class="caption-btn" :aria-label="maximized ? '还原' : '最大化'" @click="windowAction('maximize')"><Icon :name="maximized ? 'restore' : 'maximize'" :size="10" /></button>
          <button class="caption-btn close" aria-label="关闭" @click="windowAction('close')"><Icon name="close" :size="11" /></button>
        </div>
      </div>
    </header>

    <!-- Error Banner -->
    <div>
      <div v-if="error" class="error-banner" role="alert">
        <span class="error-banner-text">{{ error }}</span>
        <button class="btn-ghost error-dismiss" @click="error = ''">关闭</button>
      </div>
    </div>

    <!-- 2-Column Workspace -->
    <main class="workspace">
      <section class="queue-column">
        <div class="queue-toolbar">
          <nav class="tabs" aria-label="列表筛选">
            <button class="tab-btn" :aria-pressed="tab === 'all'" @click="tab = 'all'">
              全部 <span class="tab-count">{{ fullRows.length }}</span>
            </button>
            <button class="tab-btn" :aria-pressed="tab === 'enabled'" @click="tab = 'enabled'">
              已启用 <span class="tab-count">{{ active.length }}</span>
            </button>
            <button class="tab-btn" :aria-pressed="tab === 'missing'" @click="tab = 'missing'">
              缺失记录 <span class="tab-count" :class="{ warn: missingCount > 0 }">{{ missingCount }}</span>
            </button>
            <button class="tab-btn" :aria-pressed="tab === 'history'" @click="tab = 'history'">
              卸载历史 <span class="tab-count">{{ catalog?.history.length ?? 0 }}</span>
            </button>
          </nav>

          <div class="search-cluster">
            <form class="search-box" :class="{ 'has-value': search.length > 0 }" @submit.prevent="searchMode === 'locate' && locateNext()">
              <Icon name="search" :size="13" />
              <input
                ref="searchInput"
                v-model="search"
                :aria-label="searchMode === 'filter' ? '筛选模组' : '定位模组'"
                :placeholder="searchMode === 'filter' ? '筛选模组 (Ctrl+F)' : '输入名称回车定位'"
              >
              <div class="search-controls">
                <button v-if="search" type="button" class="search-clear" aria-label="清空搜索" @click="search = ''">×</button>
                <button
                  type="button"
                  class="mode-pill"
                  :class="{ active: searchMode === 'locate' }"
                  :title="searchMode === 'filter' ? '切换为定位跳转模式（保留完整排序）' : '切回实时筛选模式'"
                  @click="searchMode = searchMode === 'filter' ? 'locate' : 'filter'"
                >
                  {{ searchMode === 'filter' ? '筛选' : '定位' }}
                </button>
              </div>
            </form>

            <button v-if="searchMode === 'locate' && search.trim()" class="btn-secondary locate-next-btn" @click="locateNext">下一个</button>
            <button class="btn-secondary mobile-detail-btn" :aria-expanded="detailOpen" @click="detailOpen = !detailOpen">
              {{ detailOpen ? '收起档案' : 'MOD 档案' }}
            </button>
          </div>
        </div>

        <ModPane
          v-if="tab !== 'history'"
          ref="pane"
          :rows="rows"
          :selected="selected"
          :enabled="enabled"
          :positions="positions"
          :locked="busy"
          :filtered="filtered"
          @select="select"
          @toggle="toggleRow"
          @move="before => move(selected, before)"
        />

        <section v-else class="list-shell">
          <div class="list-meta">
            <span class="list-meta-item">支持 Ctrl / Shift / Ctrl+A 多选 · 清除不影响磁盘与游戏配置</span>
            <span class="list-meta-item list-meta-right">共 {{ historyRows.length }} 条</span>
          </div>
          <div class="list-scroll">
            <p v-if="!historyRows.length" class="empty-state">没有符合条件的卸载历史</p>
            <button
              v-for="entry in historyRows"
              :key="entry.path"
              class="history-row"
              :class="{ 'is-selected': selectedHistory.has(entry.path) }"
              :aria-pressed="selectedHistory.has(entry.path) || historyDetail?.path === entry.path"
              @click="selectHistory(entry, $event)"
            >
              <span class="history-info">
                <strong>{{ entry.title }}</strong>
                <small>{{ entry.source }} · {{ entry.outcome || '已移除' }}</small>
              </span>
              <time>{{ new Date(entry.missingSince).toLocaleDateString() }}</time>
            </button>
          </div>
        </section>

        <!-- Floating Multi-select Context Action Dock (MODs or History) -->
        <Transition name="dock">
          <div v-if="tab !== 'history' && selected.size > 0" class="selection-dock" role="toolbar" aria-label="批量操作">
            <div class="dock-badge">
              <span class="diamond-dot active" aria-hidden="true"></span>
              <span>已选 <strong>{{ selected.size }}</strong></span>
            </div>

            <div class="dock-group">
              <button class="dock-btn dock-enable" :disabled="busy || !canEnableSelected" title="启用所选 MOD" @click="toggle(selectedIds, true)">
                <Icon name="check" :size="12" /><span>启用</span>
              </button>
              <button class="dock-btn" :disabled="busy || !canDisableSelected" title="停用所选 MOD" @click="toggle(selectedIds, false)">
                <Icon name="minus" :size="12" /><span>停用</span>
              </button>
            </div>

            <span class="dock-sep" aria-hidden="true"></span>

            <div class="dock-group">
              <button class="dock-btn" :disabled="!canOrder" :title="filtered ? '清除筛选后可排序' : '移至列表顶部'" @click="moveEdge(true)">
                <Icon name="to-top" :size="12" /><span>置顶</span>
              </button>
              <button class="dock-btn" :disabled="!canOrder" :title="filtered ? '清除筛选后可排序' : '移至列表底部'" @click="moveEdge(false)">
                <Icon name="to-bottom" :size="12" /><span>置底</span>
              </button>
              <form class="dock-jump" :class="{ 'is-disabled': !canOrder }" @submit.prevent="moveSelected">
                <span class="dock-jump-prefix" aria-hidden="true">#</span>
                <input v-model.number="jump" type="number" min="1" :max="work.order.length" :disabled="!canOrder" aria-label="目标序号" placeholder="序号">
                <button type="submit" class="dock-jump-go" :disabled="!canOrder || !jump" title="移动至指定序号" aria-label="移动至指定序号">
                  <Icon name="arrow-right" :size="12" />
                </button>
              </form>
            </div>

            <span class="dock-sep" aria-hidden="true"></span>

            <button class="dock-close" title="取消选择 (Esc)" aria-label="取消选择" @click="selected = new Set()">
              <Icon name="close" :size="11" />
            </button>
          </div>
          <div v-else-if="tab === 'history' && selectedHistory.size > 0" class="selection-dock" role="toolbar" aria-label="批量清除历史">
            <div class="dock-badge">
              <span class="diamond-dot active" aria-hidden="true"></span>
              <span>已选 <strong>{{ selectedHistory.size }}</strong> 条</span>
            </div>

            <div class="dock-group">
              <button
                class="dock-btn dock-danger"
                :disabled="busy || dirty"
                :title="dirty ? '请先应用或放弃未保存修改' : '直接清除所选卸载历史 (Delete)'"
                @click="forgetHistory([...selectedHistory])"
              >
                <Icon name="trash" :size="12" /><span>清除所选</span>
              </button>
              <button
                v-if="selectedHistory.size < historyRows.length"
                class="dock-btn"
                :disabled="busy"
                title="全选当前列表 (Ctrl+A)"
                @click="selectedHistory = new Set(historyRows.map(item => item.path))"
              >
                <span>全选</span>
              </button>
            </div>

            <span class="dock-sep" aria-hidden="true"></span>

            <button class="dock-close" title="取消选择 (Esc)" aria-label="取消选择" @click="selectedHistory = new Set()">
              <Icon name="close" :size="11" />
            </button>
          </div>
        </Transition>
      </section>

      <InspectorPane
        :open="detailOpen"
        :reviewing="reviewing"
        :tab="tab"
        :info="info"
        :history-detail="historyDetail"
        :enabled="enabled"
        :position="info ? positions.get(info.id) : undefined"
        :active-count="active.length"
        :added-count="summary.added.length"
        :removed-count="summary.removed.length"
        :reordered-count="summary.reordered"
        :cleared-count="summary.cleared.length"
        :dirty="dirty"
        :busy="busy"
        @close="detailOpen = false"
        @cancel-review="reviewing = false"
        @open-diff="dialog = 'diff'"
        @apply="load('apply', work)"
        @open-folder="openFolder"
        @open-workshop="openWorkshop"
        @remove="startRemoval"
        @clear-record="clearRecord"
        @forget-history="historyDetail && forgetHistory([historyDetail.path])"
      />
    </main>

    <!-- Bottom Action Bar -->
    <footer class="action-bar">
      <div class="status-left">
        <span class="status-dot" :class="busy ? 'busy' : dirty ? 'dirty' : 'ok'"></span>
        <span v-if="busy" class="status-label">正在处理本机配置…</span>
        <div v-else-if="dirty" class="change-pills">
          <span class="badge badge-workshop">已启用 {{ active.length }} 项</span>
          <span v-if="summary.added.length" class="badge badge-active">+{{ summary.added.length }} 启用</span>
          <span v-if="summary.removed.length" class="badge badge-danger">-{{ summary.removed.length }} 停用</span>
          <span v-if="summary.reordered" class="badge badge-local">↕ {{ summary.reordered }} 调序</span>
          <span v-if="summary.cleared.length" class="badge badge-warn">清理 {{ summary.cleared.length }} 缺失</span>
        </div>
        <span v-else class="status-label">{{ message || `与游戏配置一致 · 当前启用 ${active.length} / ${fullRows.length} 项` }}</span>
      </div>

      <div class="action-right">
        <button class="btn-ghost btn-icon" :disabled="!past.length || busy" title="撤销 (Ctrl+Z)" aria-label="撤销" @click="undo"><Icon name="undo" /></button>
        <button class="btn-ghost btn-icon" :disabled="!future.length || busy" title="重做 (Ctrl+Shift+Z)" aria-label="重做" @click="redo"><Icon name="redo" /></button>
        <button v-if="dirty" class="btn-ghost" :disabled="busy" @click="discardChanges">放弃修改</button>
        <button v-if="dirty" class="btn-secondary" :disabled="busy" @click="dialog = 'diff'">查看差异</button>
        <button v-if="dirty" class="btn-primary" :disabled="busy" @click="beginReview">检查并应用</button>
        <button
          :class="dirty ? 'btn-secondary' : 'btn-primary'"
          :disabled="busy || dirty || !catalog?.game"
          :title="!catalog?.game ? '请先选择游戏目录' : dirty ? '请先应用或放弃当前修改后再启动游戏' : '通过 Steam 以 MOD 模式启动《废墟图书馆》'"
          @click="launchGame"
        >
          <Icon name="play" :size="12" />
          <span>启动游戏</span>
        </button>
      </div>
    </footer>

    <!-- Modal Dialogs -->
    <Transition name="modal">
      <div v-if="dialog" class="veil" @click.self="!busy && (dialog = undefined)">
        <article ref="dialogElement" class="dialog" :class="dialogClass" role="dialog" aria-modal="true" tabindex="-1" @keydown.esc="!busy && (dialog = undefined)">
          <header>
            <div class="dialog-title-wrap">
              <span class="diamond-dot" :class="dialog === 'remove' ? 'danger' : 'active'" aria-hidden="true"></span>
              <h2>{{ { diff: '前后加载队列差异', errors: '目录扫描问题', remove: '移除 MOD', results: '移除处理结果' }[dialog] }}</h2>
            </div>
            <button class="btn-ghost btn-icon dialog-close" :disabled="busy" aria-label="关闭弹窗" title="关闭 (Esc)" @click="dialog = undefined">
              <Icon name="close" :size="12" />
            </button>
          </header>

          <RemovalDialog
            v-if="dialog === 'remove' && removal"
            :key="removal.id"
            :mod="removal"
            :busy="busy"
            @cancel="dialog = undefined"
            @confirm="options => load('remove', options)"
          />

          <div v-if="dialog === 'remove' && error" class="dialog-error-strip" role="alert">{{ error }}</div>

          <template v-if="dialog === 'results'">
            <div class="dialog-body">
              <div v-for="(result, i) in outcomes" :key="i" class="result-item">{{ result }}</div>
            </div>
            <div class="dialog-footer">
              <button class="btn-primary" @click="dialog = undefined">完成</button>
            </div>
          </template>

          <div v-if="dialog === 'diff'" class="dialog-body">
            <div class="change-pills">
              <span class="badge badge-active">+{{ summary.added.length }} 新增启用</span>
              <span class="badge badge-danger">-{{ summary.removed.length }} 停用</span>
              <span class="badge badge-workshop">↕ {{ summary.moved.length }} 序号变动</span>
              <span v-if="summary.cleared.length" class="badge badge-warn">清除 {{ summary.cleared.length }} 缺失记录</span>
            </div>
            <div class="diff-grid">
              <div class="diff-col">
                <h3>游戏当前队列（{{ summary.before.length }}）</h3>
                <ol class="diff-list">
                  <li v-for="(id, i) in summary.before" :key="id" class="diff-item" :class="{ removed: summary.removedSet.has(id), moved: summary.movedSet.has(id) }">
                    <span class="diff-num">#{{ String(i + 1).padStart(2, '0') }}</span>
                    <span class="diff-name">{{ title(id) }}</span>
                    <span v-if="summary.movedSet.has(id)" class="diff-delta">→ #{{ String(afterPositions.get(id) ?? 0).padStart(2, '0') }}</span>
                  </li>
                </ol>
              </div>
              <div class="diff-col">
                <h3>应用后的队列（{{ summary.after.length }}）</h3>
                <ol class="diff-list">
                  <li v-for="(id, i) in summary.after" :key="id" class="diff-item" :class="{ added: summary.addedSet.has(id), moved: summary.movedSet.has(id) }">
                    <span class="diff-num">#{{ String(i + 1).padStart(2, '0') }}</span>
                    <span class="diff-name">{{ title(id) }}</span>
                    <span v-if="summary.movedSet.has(id)" class="diff-delta">原 #{{ String(beforePositions.get(id) ?? 0).padStart(2, '0') }}</span>
                  </li>
                </ol>
              </div>
            </div>
          </div>

          <div v-if="dialog === 'errors'" class="dialog-body">
            <div v-for="item in catalog?.errors" :key="item" class="result-item is-warn">{{ item }}</div>
          </div>
        </article>
      </div>
    </Transition>
  </div>
</template>
