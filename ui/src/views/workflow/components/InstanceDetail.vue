<template>
  <el-dialog v-model="open" :title="d ? `${d.title}（${d.definitionName} v${d.version}）` : '單據明細'" width="860px" append-to-body destroy-on-close @closed="$emit('closed')">
    <div v-loading="loading" style="min-height: 160px">
      <template v-if="d">
        <el-descriptions :column="3" border size="small">
          <el-descriptions-item label="狀態"><el-tag :type="statusTag(d.status).type">{{ statusTag(d.status).text }}</el-tag></el-descriptions-item>
          <el-descriptions-item label="起單人">{{ d.initiator }}</el-descriptions-item>
          <el-descriptions-item label="業務編號">{{ d.businessKey || '—' }}</el-descriptions-item>
          <el-descriptions-item label="起單時間">{{ fmt(d.startTime) }}</el-descriptions-item>
          <el-descriptions-item label="結束時間">{{ fmt(d.endTime) || '—' }}</el-descriptions-item>
          <el-descriptions-item label="單號">{{ d.docNo || d.instanceId }}</el-descriptions-item>
          <el-descriptions-item v-if="Object.keys(d.data || {}).length && !isDyn" label="表單資料" :span="3">
            <el-tag v-for="(v, k) in d.data" :key="k" type="info" style="margin-right: 6px">{{ k }}：{{ typeof v === 'object' ? JSON.stringify(v) : v }}</el-tag>
          </el-descriptions-item>
        </el-descriptions>
        <el-alert v-if="d.parent" type="info" :closable="false" show-icon style="margin-top: 10px">
          <template #title>這是子單，來自主單 <el-link type="primary" @click="reload(d.parent.instanceId)">#{{ d.parent.instanceId }} {{ d.parent.title }}</el-link>（{{ statusTag(d.parent.status).text }}）</template>
        </el-alert>
        <div v-if="d.children && d.children.length" style="margin-top: 10px">
          <b>子流程單據</b>
          <div v-for="k in d.children" :key="k.instanceId" style="margin-top: 4px">
            <el-link type="primary" @click="reload(k.instanceId)">#{{ k.instanceId }} {{ k.title }}</el-link>
            <el-tag size="small" :type="statusTag(k.status).type" style="margin-left: 8px">{{ statusTag(k.status).text }}</el-tag>
            <span class="hint" style="margin-left: 6px">{{ k.definitionName }}</span>
          </div>
        </div>
        <TaskForm v-if="isDyn" :key="d.instanceId + '-' + d.tasks.length + d.status" ref="taskFormRef" :instance-id="d.instanceId" />
        <el-alert v-if="d.status === 'paused'" type="error" :closable="false" show-icon style="margin-top: 10px" :title="d.pauseReason || '流程暫停'" description="請管理員補好組織資料（部門主管、角色、職務）後恢復，或直接指定簽核人。" />

        <!-- 我的待辦處理 -->
        <el-card v-if="mine" shadow="never" class="box">
          <template #header><b>需要你處理：{{ mine.nodeName }}{{ KIND_TEXT[mine.kind] }}</b></template>
          <div v-if="mine.kind === 'resubmit'" style="margin-bottom: 10px">
            <div class="hint" style="margin-bottom: 8px">這張單被退回，修正資料後重新送出，會從第一關重新開始。</div>
            <DataEditor v-model="rows" />
          </div>
          <el-input v-model="comment" type="textarea" :rows="2" maxlength="300" show-word-limit placeholder="意見（選填；退回、否決建議填寫）" />
          <div v-if="phrases.length" class="phr"><span class="hint">常用片語：</span><el-tag v-for="p in phrases" :key="p" size="small" effect="plain" class="ph" @click="comment = (comment ? comment + '；' : '') + p">{{ p }}</el-tag></div>
          <div class="btns">
            <template v-if="mine.kind === 'resubmit'">
              <el-button type="primary" :loading="busy" @click="act('resubmit')">重新送出</el-button>
            </template>
            <template v-else>
              <el-button type="primary" :loading="busy" @click="act('approve')">同意</el-button>
              <el-button v-if="mine.kind === 'normal'" type="danger" plain :loading="busy" @click="act('reject')">否決</el-button>
              <el-button :loading="busy" @click="act('returnPrevious')">{{ mine.kind === 'addsign' ? '退回給原簽核人' : '退回上一關' }}</el-button>
              <el-button v-if="mine.kind === 'normal'" :loading="busy" @click="act('returnInitiator')">退回起單人</el-button>
              <el-button :loading="busy" @click="pick('transfer')">轉交</el-button>
              <el-button v-if="mine.kind === 'normal'" :loading="busy" @click="pick('addSign')">加簽</el-button>
            </template>
          </div>
        </el-card>

        <el-divider content-position="left">簽核紀錄</el-divider>
        <el-timeline>
          <el-timeline-item v-for="l in d.logs" :key="l.logId" :timestamp="fmt(l.createTime)" placement="top" :type="logType(l.action)">
            <b>{{ l.user }}</b> {{ ACTION_TEXT[l.action] || l.action }}<span v-if="l.nodeName" class="node">・{{ l.nodeName }}</span>
            <div v-if="l.comment" class="cm">{{ l.comment }}</div>
          </el-timeline-item>
        </el-timeline>

        <el-divider content-position="left">待辦明細</el-divider>
        <el-table :data="d.tasks" size="small">
          <el-table-column label="關卡" min-width="120"><template #default="{ row }">{{ row.nodeName }}{{ KIND_TEXT[row.kind] }}</template></el-table-column>
          <el-table-column label="簽核人" width="140"><template #default="{ row }">{{ row.assignee }}<el-tag v-if="row.onBehalfOf" size="small" type="warning" style="margin-left: 4px">代 {{ row.onBehalfOf }}</el-tag></template></el-table-column>
          <el-table-column label="狀態" width="100"><template #default="{ row }">{{ TASK_STATUS[row.status] || row.status }}</template></el-table-column>
          <el-table-column label="意見" prop="comment" min-width="140" show-overflow-tooltip />
          <el-table-column label="時間" width="150"><template #default="{ row }">{{ fmt(row.finishTime || row.createTime) }}</template></el-table-column>
          <el-table-column label="期限" width="150"><template #default="{ row }">{{ fmt(row.dueTime) }}</template></el-table-column>
        </el-table>
      </template>
    </div>

    <template #footer v-if="d">
      <el-button icon="Printer" @click="print">列印</el-button>
      <el-button v-if="canWithdraw" type="warning" plain @click="withdraw">撤回</el-button>
      <el-button v-if="d.status === 'paused' && canResume" type="primary" plain @click="resumeOpen = true">恢復流程</el-button>
      <el-button @click="open = false">關閉</el-button>
    </template>

    <!-- 轉交／加簽：選人 -->
    <el-dialog v-model="pickOpen" :title="pickAction === 'transfer' ? '轉交給' : '加簽（可選多人）'" width="420px" append-to-body>
      <el-select v-model="picked" :multiple="pickAction === 'addSign'" filterable remote :remote-method="search" placeholder="輸入帳號搜尋" style="width: 100%" @visible-change="v => v && !options.length && search('')">
        <el-option v-for="u in options" :key="u.userId" :label="`${u.nickName}（${u.userName}）`" :value="u.userId" />
      </el-select>
      <template #footer><el-button @click="pickOpen = false">取消</el-button><el-button type="primary" :disabled="!picked || (Array.isArray(picked) && !picked.length)" @click="confirmPick">確定</el-button></template>
    </el-dialog>

    <!-- 恢復 -->
    <el-dialog v-model="resumeOpen" title="恢復流程" width="440px" append-to-body>
      <div class="hint" style="margin-bottom: 8px">不指定人員：重新用組織資料尋找簽核人。指定人員：由他們處理目前這一關。</div>
      <el-select v-model="resumeUsers" multiple filterable remote :remote-method="search" placeholder="（選填）指定簽核人" style="width: 100%" @visible-change="v => v && !options.length && search('')">
        <el-option v-for="u in options" :key="u.userId" :label="`${u.nickName}（${u.userName}）`" :value="u.userId" />
      </el-select>
      <template #footer><el-button @click="resumeOpen = false">取消</el-button><el-button type="primary" @click="doResume">恢復</el-button></template>
    </el-dialog>
  </el-dialog>
</template>

<script setup>
import { ref, computed, getCurrentInstance } from 'vue'
import DataEditor from './DataEditor.vue'
import TaskForm from '@/views/dynamic/TaskForm.vue'
import { statusTag, TASK_STATUS, ACTION_TEXT, KIND_TEXT, toRows, fromRows, fmt } from './wfText'
import { searchUsers } from './org'
import { getInstance, actTask, withdrawInstance, resumeInstance, myPhrases } from '@/api/workflow'
import useUserStore from '@/store/modules/user'

const emit = defineEmits(['closed', 'changed'])
const { proxy } = getCurrentInstance()
const user = useUserStore()
const open = ref(false); const loading = ref(false); const busy = ref(false)
const d = ref(null); const comment = ref(''); const rows = ref([])
const pickOpen = ref(false); const pickAction = ref(''); const picked = ref(null); const options = ref([])
const resumeOpen = ref(false); const resumeUsers = ref([]); const taskFormRef = ref(null)
const phrases = ref([])
myPhrases().then(r => { phrases.value = r.data || [] }).catch(() => {})
const isDyn = computed(() => !!d.value?.businessKey?.startsWith('dyn:'))

const mine = computed(() => d.value?.tasks.find(t => t.assigneeId === user.id && t.status === 'pending' && d.value.status !== 'paused'))
const canWithdraw = computed(() => d.value && d.value.initiatorId === user.id && ['running', 'returned', 'paused'].includes(d.value.status))
const canResume = computed(() => user.permissions.includes('*:*:*') || user.permissions.includes('wf:instance:resume'))
const logType = a => ({ approved: 'success', rejected: 'danger', withdrawn: 'info', returned: 'warning', returnPrevious: 'warning', returnInitiator: 'warning', reject: 'danger', pause: 'danger' }[a] || 'primary')

const esc = s => String(s ?? '').replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]))
function print() {
  const x = d.value
  const w = window.open('', '_blank')
  if (!w) return proxy.$modal.msgWarning('瀏覽器擋住了列印視窗，請允許彈出視窗')
  const sig = uid => (x.signatures || {})[uid]
  const data = Object.entries(x.data || {}).map(([k, v]) => `<tr><th>${esc(k)}</th><td>${esc(typeof v === 'object' ? JSON.stringify(v) : v)}</td></tr>`).join('')
  const done = x.tasks.filter(t => t.status !== 'cancelled' && t.status !== 'waiting' && t.kind !== 'resubmit')
  const sign = done.map(t => `<tr><td>${esc(t.nodeName)}${t.kind === 'addsign' ? '（加簽）' : ''}</td><td>${esc(t.assignee)}${t.onBehalfOf ? '（代 ' + esc(t.onBehalfOf) + '）' : ''}</td><td>${esc(TASK_STATUS[t.status] || t.status)}</td><td>${esc(t.comment)}</td><td>${esc(fmt(t.finishTime))}</td><td class="sg">${t.status === 'approved' && sig(t.assigneeId) ? `<img src="${sig(t.assigneeId)}">` : ''}</td></tr>`).join('')
  w.document.write(`<!doctype html><html><head><meta charset="utf-8"><title>${esc(x.title)}</title><style>
    body{font-family:"Microsoft JhengHei",sans-serif;margin:24px;color:#222}h1{font-size:20px;text-align:center;margin:0 0 4px}.sub{text-align:center;color:#666;margin-bottom:14px;font-size:13px}
    table{width:100%;border-collapse:collapse;margin-bottom:14px;font-size:13px}th,td{border:1px solid #888;padding:6px 8px;text-align:left;vertical-align:middle}th{background:#f2f2f2;width:120px}
    .h th{width:auto;text-align:center}.sg{width:110px;height:48px;text-align:center}.sg img{max-height:44px;max-width:100px}h2{font-size:15px;margin:14px 0 6px}
    @media print{body{margin:8mm}}.phr { margin-top: 6px }
.ph { cursor: pointer; margin-right: 6px }
</style></head><body>
    <h1>${esc(x.definitionName)}</h1><div class="sub">單號 ${esc(x.docNo || x.instanceId)}　列印時間 ${esc(new Date().toLocaleString())}</div>
    <table><tr><th>標題</th><td colspan="3">${esc(x.title)}</td></tr><tr><th>起單人</th><td>${esc(x.initiator)}</td><th>起單時間</th><td>${esc(fmt(x.startTime))}</td></tr>
    <tr><th>狀態</th><td>${esc(statusTag(x.status).text)}</td><th>結束時間</th><td>${esc(fmt(x.endTime)) || '—'}</td></tr></table>
    ${data ? `<h2>表單資料</h2><table>${data}</table>` : ''}
    <h2>簽核紀錄</h2><table class="h"><tr><th>關卡</th><th>簽核人</th><th>結果</th><th>意見</th><th>時間</th><th>簽名</th></tr>${sign}</table>
    <script>window.onload=function(){window.print()}<\/script></body></html>`)
  w.document.close()
}

async function show(id) {
  open.value = true
  await reload(id)
}
async function reload(id = d.value?.instanceId) {
  loading.value = true
  try {
    d.value = (await getInstance(id)).data
    comment.value = ''; rows.value = toRows(d.value.data)
  } catch (e) { open.value = false } finally { loading.value = false }
}

async function run(fn, msg) {
  busy.value = true
  try { await fn(); proxy.$modal.msgSuccess(msg); emit('changed'); await reload() } finally { busy.value = false }
}
async function act(action) {
  if (action === 'approve' && taskFormRef.value) { try { await taskFormRef.value.saveIfDirty() } catch { return } }
  if (['reject', 'returnPrevious', 'returnInitiator'].includes(action) && !comment.value.trim()) return proxy.$modal.msgWarning('請填寫意見')
  const body = { action, comment: comment.value || null }
  if (action === 'resubmit') body.data = fromRows(rows.value)
  return run(() => actTask(mine.value.taskId, body), '已處理')
}
function pick(action) { pickAction.value = action; picked.value = action === 'addSign' ? [] : null; pickOpen.value = true }
function confirmPick() {
  const body = pickAction.value === 'transfer' ? { action: 'transfer', toUserId: picked.value, comment: comment.value || null } : { action: 'addSign', userIds: picked.value, comment: comment.value || null }
  pickOpen.value = false
  return run(() => actTask(mine.value.taskId, body), pickAction.value === 'transfer' ? '已轉交' : '已加簽')
}
function withdraw() { proxy.$modal.confirm('撤回後這張單結束，無法恢復，確定撤回？').then(() => run(() => withdrawInstance(d.value.instanceId, null), '已撤回')).catch(() => {}) }
function doResume() { resumeOpen.value = false; return run(() => resumeInstance(d.value.instanceId, resumeUsers.value.length ? resumeUsers.value : null), '已恢復') }
function search(q) { searchUsers(q).then(r => { options.value = r }) }

defineExpose({ show })
</script>

<style scoped>
.box { margin-top: 14px }
.btns { margin-top: 12px }
.hint { color: #909399; font-size: 12px }
.node { color: #909399 }
.cm { color: #606266; background: #f5f7fa; padding: 6px 10px; border-radius: 4px; margin-top: 4px }
</style>
