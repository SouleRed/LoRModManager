<script setup lang="ts">
import { computed, onMounted, ref } from 'vue';
import { call, type Mod } from './bridge';
import ModImage from './ModImage.vue';
import Icon from './Icon.vue';

const props = defineProps<{ mod: Mod; busy: boolean }>();
const emit = defineEmits<{
  confirm: [options: { id: string; targets: { path: string; deleteFiles: boolean; unsubscribe: boolean }[]; clearRecord: boolean }];
  cancel: [];
}>();

const copies = ref(props.mod.paths.map((path, index) => ({
  path,
  source: props.mod.sources[index] ?? '本地',
  deleteFiles: false,
  unsubscribe: false,
})));
const subscriptions = ref<Record<string, boolean>>({});
const checking = ref(false);
const steamError = ref('');
const clearRecord = ref(false);

const chosen = computed(() => copies.value.filter(copy => copy.deleteFiles || copy.unsubscribe));
const deleteCount = computed(() => copies.value.filter(copy => copy.deleteFiles).length);
const unsubCount = computed(() => copies.value.filter(copy => copy.unsubscribe).length);
const canConfirm = computed(() => !props.busy && (chosen.value.length > 0 || clearRecord.value));

const confirmLabel = computed(() => {
  if (props.busy) return '正在处理…';
  const parts: string[] = [];
  if (deleteCount.value) parts.push(`移入回收站 (${deleteCount.value})`);
  if (unsubCount.value) parts.push(`退订 (${unsubCount.value})`);
  if (clearRecord.value) parts.push('清除记录');
  return parts.length ? `确认执行：${parts.join(' + ')}` : '请先选择移除操作';
});

const allSelected = computed(() =>
  copies.value.length > 0 &&
  copies.value.every(copy => copy.deleteFiles && (!subscriptions.value[copy.path] || copy.unsubscribe)) &&
  clearRecord.value,
);

function selectCompleteRemoval() {
  if (props.busy) return;
  const next = !allSelected.value;
  for (const copy of copies.value) {
    copy.deleteFiles = next;
    if (subscriptions.value[copy.path]) copy.unsubscribe = next;
  }
  clearRecord.value = next;
}

onMounted(async () => {
  if (!copies.value.some(copy => copy.source === '工坊')) return;
  checking.value = true;
  try {
    subscriptions.value = (await call('subscriptions', { id: props.mod.id })).subscriptions ?? {};
  } catch {
    steamError.value = '无法确认 Steam 订阅状态。请打开并登录 Steam 后重试。';
  } finally {
    checking.value = false;
  }
});
</script>

<template>
  <div class="dialog-body removal-body">
    <!-- Target MOD Identity Card -->
    <div class="removal-target">
      <ModImage :id="mod.id" :available="mod.cover !== null" />
      <div class="removal-target-meta">
        <div class="removal-target-head">
          <h3>{{ mod.title }}</h3>
          <span class="badge" :class="mod.copies > 1 ? 'badge-warn' : mod.sources[0] === '工坊' ? 'badge-workshop' : 'badge-local'">
            {{ mod.copies > 1 ? `${mod.copies} 个副本` : (mod.sources[0] || '本地') }}
          </span>
        </div>
        <code class="removal-target-id">{{ mod.id }}</code>
      </div>
      <button
        type="button"
        class="btn-ghost removal-quick-btn"
        :disabled="busy || checking"
        @click="selectCompleteRemoval"
      >
        {{ allSelected ? '取消全选' : '彻底移除' }}
      </button>
    </div>

    <!-- Recycle Bin Safety Notice -->
    <div class="removal-notice">
      <Icon name="shield" :size="14" />
      <span>删除的安装文件将移入 <strong>Windows 回收站</strong>，不会永久抹除磁盘数据。</span>
    </div>

    <!-- Steam Subscription Loading / Error -->
    <div v-if="checking" class="removal-status">
      <span class="mini-spinner" aria-hidden="true"></span>
      <span>正在读取 Steam 创意工坊订阅状态…</span>
    </div>
    <div v-else-if="steamError" class="removal-warn-banner">
      <Icon name="warn" :size="14" />
      <span>{{ steamError }}</span>
    </div>

    <!-- Copy Options -->
    <div class="removal-section-label">安装副本（{{ copies.length }}）</div>
    <div class="removal-copies">
      <div
        v-for="copy in copies"
        :key="copy.path"
        class="copy-option"
        :class="{ 'is-armed': copy.deleteFiles || copy.unsubscribe }"
      >
        <div class="copy-option-head">
          <span class="badge" :class="copy.source === '工坊' ? 'badge-workshop' : 'badge-local'">{{ copy.source }}副本</span>
          <span v-if="subscriptions[copy.path]" class="copy-sub-pill">Steam 已订阅</span>
        </div>
        <span class="path-text">{{ copy.path }}</span>

        <div class="copy-checks">
          <label class="custom-check" :class="{ 'is-checked': copy.deleteFiles, 'is-danger': copy.deleteFiles }">
            <input v-model="copy.deleteFiles" type="checkbox" :disabled="busy">
            <span class="check-box" aria-hidden="true"><Icon name="check" :size="10" /></span>
            <span class="check-copy">
              <strong>删除安装文件</strong>
              <small>将此副本文件夹移入回收站</small>
            </span>
          </label>

          <label
            v-if="subscriptions[copy.path]"
            class="custom-check"
            :class="{ 'is-checked': copy.unsubscribe, 'is-danger': copy.unsubscribe }"
          >
            <input v-model="copy.unsubscribe" type="checkbox" :disabled="busy">
            <span class="check-box" aria-hidden="true"><Icon name="check" :size="10" /></span>
            <span class="check-copy">
              <strong>同时取消 Steam 创意工坊订阅</strong>
              <small>防止 Steam 客户端后续自动重新下载</small>
            </span>
          </label>
        </div>

        <div v-if="copy.deleteFiles && subscriptions[copy.path] && !copy.unsubscribe" class="copy-inline-warn">
          保留订阅时，Steam 客户端可能会自动重新下载此副本。
        </div>
      </div>
    </div>

    <!-- Game Config Record Option -->
    <div class="removal-section-label">游戏配置记录</div>
    <label class="custom-check record-card" :class="{ 'is-checked': clearRecord }">
      <input v-model="clearRecord" type="checkbox" :disabled="busy">
      <span class="check-box" aria-hidden="true"><Icon name="check" :size="10" /></span>
      <span class="check-copy">
        <strong>清除游戏内的排序与启停记录</strong>
        <small>
          {{
            clearRecord && copies.some(copy => !copy.deleteFiles)
              ? '仍保留在磁盘的同包副本下次扫描时会重新出现在列表末尾，且为停用状态。'
              : '从游戏 MOD 配置文件中移除此包 ID 的历史条目。'
          }}
        </small>
      </span>
    </label>
  </div>

  <div class="dialog-footer removal-footer">
    <button class="btn-ghost" :disabled="busy" @click="emit('cancel')">取消</button>
    <button
      class="btn-danger"
      :disabled="!canConfirm"
      @click="emit('confirm', { id: mod.id, targets: chosen.map(({ path, deleteFiles, unsubscribe }) => ({ path, deleteFiles, unsubscribe })), clearRecord })"
    >
      {{ confirmLabel }}
    </button>
  </div>
</template>

<style scoped>
.removal-body { gap: 12px; }

.removal-target {
  display: flex; align-items: center; gap: 12px;
  padding: 11px 12px; border-radius: 8px;
  background: var(--card); border: 1px solid var(--border);
}
.removal-target :deep(.row-cover-frame) { width: 44px; height: 44px; }
.removal-target-meta { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 3px; }
.removal-target-head { display: flex; align-items: center; gap: 8px; min-width: 0; }
.removal-target-head h3 {
  font-size: 14.5px; font-weight: 600; line-height: 1.3; color: var(--text);
  min-width: 0; flex: 0 1 auto; overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
}
.removal-target-id {
  font-family: var(--font-mono); font-size: 11.5px; color: var(--text-gold);
  overflow: hidden; text-overflow: ellipsis; white-space: nowrap;
}
.removal-quick-btn { height: 28px; padding: 0 10px; font-size: 12px; border: 1px solid var(--border); flex: none; }

.removal-notice, .removal-status, .removal-warn-banner {
  display: flex; align-items: center; gap: 8px;
  padding: 8px 12px; border-radius: 7px; font-size: 12px;
}
.removal-notice { background: rgba(143, 194, 122, 0.08); border: 1px solid rgba(143, 194, 122, 0.24); color: #b8d8ab; }
.removal-notice strong { color: #d7f1cc; font-weight: 600; }
.removal-status { background: rgba(216, 184, 120, 0.07); border: 1px solid rgba(216, 184, 120, 0.22); color: var(--gold-light); }
.removal-warn-banner { background: rgba(229, 169, 76, 0.1); border: 1px solid rgba(229, 169, 76, 0.34); color: #f3c87d; }

.mini-spinner {
  width: 13px; height: 13px; border-radius: 50%; flex: none;
  border: 1.8px solid rgba(216, 184, 120, 0.25); border-top-color: var(--gold);
  animation: spin 0.75s linear infinite;
}
@keyframes spin { to { transform: rotate(360deg); } }

.removal-section-label { font-size: 11.5px; font-weight: 600; letter-spacing: 0.04em; color: var(--muted); margin-top: 2px; }
.removal-copies { display: flex; flex-direction: column; gap: 10px; }

.copy-option {
  background: var(--input); border: 1px solid var(--border); border-radius: 8px;
  padding: 12px 13px; display: flex; flex-direction: column; gap: 8px;
  transition: border-color 0.16s ease, background 0.16s ease;
}
.copy-option.is-armed {
  border-color: rgba(226, 101, 101, 0.45);
  background: linear-gradient(180deg, rgba(226, 101, 101, 0.06) 0%, rgba(20, 20, 18, 0.96) 100%);
}
.copy-option-head { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
.copy-sub-pill {
  font-size: 11px; padding: 1px 7px; border-radius: 10px;
  background: rgba(143, 194, 122, 0.12); border: 1px solid rgba(143, 194, 122, 0.3); color: var(--success);
}
.copy-checks { display: flex; flex-direction: column; gap: 6px; margin-top: 2px; }

.custom-check {
  display: flex; align-items: flex-start; gap: 10px; padding: 8px 10px;
  border-radius: 7px; border: 1px solid var(--border); background: rgba(255, 255, 255, 0.02);
  cursor: pointer; transition: background 0.14s ease, border-color 0.14s ease;
}
.custom-check:hover { background: rgba(216, 184, 120, 0.06); border-color: rgba(216, 184, 120, 0.3); }
.custom-check:focus-within { border-color: var(--gold); box-shadow: 0 0 0 2px rgba(216, 184, 120, 0.14); }
.custom-check.is-checked { background: rgba(216, 184, 120, 0.09); border-color: rgba(216, 184, 120, 0.42); }
.custom-check.is-checked.is-danger { background: rgba(226, 101, 101, 0.1); border-color: rgba(226, 101, 101, 0.45); }
.custom-check input { position: absolute; opacity: 0; pointer-events: none; width: 0; height: 0; }

.check-box {
  width: 17px; height: 17px; margin-top: 1px; border-radius: 4px; flex: none;
  border: 1.5px solid var(--faint); background: var(--bg);
  display: grid; place-items: center; color: transparent;
  transition: background 0.14s ease, border-color 0.14s ease, color 0.14s ease;
}
.custom-check.is-checked .check-box { background: var(--gold); border-color: var(--gold-light); color: #1e1911; }
.custom-check.is-checked.is-danger .check-box { background: #c85249; border-color: #e27f77; color: #fff5f4; }

.check-copy { display: flex; flex-direction: column; gap: 2px; min-width: 0; }
.check-copy strong { font-size: 13px; font-weight: 550; color: var(--text); line-height: 1.3; }
.check-copy small { font-size: 11.5px; color: var(--muted); line-height: 1.4; }

.copy-inline-warn {
  padding: 6px 10px; border-radius: 6px;
  background: rgba(229, 169, 76, 0.1); border-left: 2.5px solid var(--warning);
  color: #f3c87d; font-size: 11.5px;
}
.record-card { background: var(--input); }
</style>
