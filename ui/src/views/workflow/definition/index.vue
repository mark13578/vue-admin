<template>
  <div class="app-container">
    <el-form :model="query" :inline="true" @submit.prevent>
      <el-form-item label="流程"><el-input v-model="query.name" placeholder="代碼或名稱" clearable style="width: 220px" @keyup.enter="getList" /></el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="getList">搜尋</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" v-hasPermi="['wf:definition:edit']" @click="create">新增流程</el-button></el-col>
      <el-col :span="1.5"><el-button plain icon="Bell" v-hasPermi="['wf:definition:edit']" @click="setupNotify">建立預設通知</el-button></el-col>
      <el-col :span="1.5"><el-button plain icon="Upload" v-hasPermi="['wf:definition:edit']" @click="pickFile">匯入</el-button><input ref="fileRef" type="file" accept=".json" hidden @change="onFile" /></el-col>
    </el-row>

    <el-table v-loading="loading" :data="rows">
      <el-table-column label="流程代碼" prop="code" min-width="140" />
      <el-table-column label="名稱" prop="name" min-width="160" />
      <el-table-column label="版本" width="80" align="center"><template #default="{ row }">v{{ row.version }}</template></el-table-column>
      <el-table-column label="狀態" width="110" align="center">
        <template #default="{ row }"><el-tag :type="row.status === '1' ? 'success' : row.status === '0' ? 'warning' : 'info'">{{ { '0': '草稿', '1': '已發布', '2': '已被取代' }[row.status] }}</el-tag></template>
      </el-table-column>
      <el-table-column label="發布時間" width="150"><template #default="{ row }">{{ fmt(row.publishTime) }}</template></el-table-column>
      <el-table-column label="備註" prop="remark" min-width="160" show-overflow-tooltip />
      <el-table-column label="操作" width="260" align="center">
        <template #default="{ row }">
          <el-button link type="primary" icon="Edit" v-hasPermi="['wf:definition:edit']" @click="edit(row)">設計</el-button>
          <el-button link type="primary" icon="Download" @click="download(row)">匯出</el-button>
          <el-button v-if="row.status === '0'" link type="success" icon="Promotion" v-hasPermi="['wf:definition:publish']" @click="publishRow(row)">發布</el-button>
          <el-button v-if="row.status === '0'" link type="danger" icon="Delete" v-hasPermi="['wf:definition:remove']" @click="remove(row)">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="query.pageNum" v-model:limit="query.pageSize" @pagination="getList" />

    <el-dialog v-model="open" fullscreen :show-close="false" destroy-on-close class="wf-dialog" @opened="opened">
      <template #header>
        <div class="dlg-head">
          <b>{{ form.definitionId ? '設計流程' : '新增流程' }}</b>
          <el-input v-model="form.code" placeholder="流程代碼（英數字）" :disabled="!!form.definitionId" style="width: 190px" />
          <el-input v-model="form.name" placeholder="流程名稱" style="width: 200px" />
          <el-input v-model="form.remark" placeholder="備註（選填）" style="width: 220px" />
          <span style="flex: 1" />
          <el-button icon="CircleCheck" @click="check">檢查</el-button>
          <el-button icon="User" @click="openPreview">預覽簽核人</el-button>
          <el-button type="primary" icon="DocumentChecked" :loading="saving" @click="save(false)">儲存草稿</el-button>
          <el-button type="success" icon="Promotion" :loading="saving" v-hasPermi="['wf:definition:publish']" @click="save(true)">儲存並發布</el-button>
          <el-button @click="close">關閉</el-button>
        </div>
      </template>

      <el-tabs v-model="tab" @tab-change="onTab" class="wf-tabs">
        <el-tab-pane label="簽核線（一般使用）" name="line"><LineWizard v-model="graph" /></el-tab-pane>
        <el-tab-pane label="進階（流程圖）" name="flow" lazy><div class="canvas-box"><BpmnCanvas v-if="tab === 'flow'" ref="canvasRef" v-model="graph" /></div></el-tab-pane>
      </el-tabs>
      <el-alert v-if="form.status === '1'" type="info" :closable="false" show-icon style="margin-top: 8px" title="目前編輯的是已發布的版本；儲存會建立新版本草稿，發布後才生效，進行中的單據不受影響。" />
    </el-dialog>

    <el-dialog v-model="previewOpen" title="預覽簽核人" width="620px" append-to-body>
      <el-form inline @submit.prevent>
        <el-form-item label="假設起單人">
          <el-select v-model="previewUser" filterable remote clearable :remote-method="searchPv" placeholder="輸入帳號搜尋" style="width: 240px" @visible-change="v => v && !pvOptions.length && searchPv('')">
            <el-option v-for="u in pvOptions" :key="u.userId" :label="`${u.nickName}（${u.userName}）`" :value="u.userId" />
          </el-select>
        </el-form-item>
        <el-form-item label="表單資料（JSON，選填）"><el-input v-model="previewData" placeholder='{"reviewer": 5, "amount": 100}' style="width: 260px" /></el-form-item>
        <el-form-item><el-button type="primary" :disabled="!previewUser" @click="runPreview">試算</el-button></el-form-item>
      </el-form>
      <el-table :data="previewRows" empty-text="選擇起單人後按「試算」">
        <el-table-column label="簽核節點" prop="name" width="150" />
        <el-table-column label="會找到">
          <template #default="{ row }">
            <span v-if="row.problem" style="color: #f56c6c">{{ row.problem }}</span>
            <span v-else-if="row.skipped" style="color: #909399">只有起單人自己，會被略過</span>
            <el-tag v-for="u in row.users" :key="u.userId" style="margin-right: 4px">{{ u.nickName }}</el-tag>
          </template>
        </el-table-column>
      </el-table>
      <div class="hint">依你現在的組織資料（部門主管、角色、職務）試算，確認流程不會因為找不到人而暫停。</div>
    </el-dialog>
  </div>
</template>

<script setup name="WfDefinition">
import { ref, reactive, provide, computed, getCurrentInstance } from 'vue'
import { ElMessageBox } from 'element-plus'
import LineWizard from '../components/LineWizard.vue'
import BpmnCanvas from '../components/BpmnCanvas.vue'
import { emptyGraph, normalizeGraph, cleanGraph, linearSteps } from '../components/graphModel'
import { loadOrg, searchUsers } from '../components/org'
import { fmt } from '../components/wfText'
import { listDefinition, getDefinition, saveDefinition, publishDefinition, delDefinition, createDefaultNotifications, validateGraph, exportDefinition, previewApprovers } from '@/api/workflow'

const { proxy } = getCurrentInstance()
const rows = ref([]); const total = ref(0); const loading = ref(false)
const query = reactive({ pageNum: 1, pageSize: 10, name: '' })
const open = ref(false); const saving = ref(false); const tab = ref('line')
const form = reactive({ definitionId: null, code: '', name: '', remark: '', status: '' })
provide('wfCode', computed(() => form.code))
const graph = ref(emptyGraph())
const canvasRef = ref(null)
const fileRef = ref(null)

const previewOpen = ref(false); const previewUser = ref(null); const pvOptions = ref([]); const previewData = ref(''); const previewRows = ref([])

function getList() { loading.value = true; listDefinition(query).then(r => { rows.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }

function openDesigner(f, g) {
  Object.assign(form, { definitionId: null, code: '', name: '', remark: '', status: '' }, f)
  graph.value = normalizeGraph(g)
  tab.value = 'line'
  open.value = true
}
function create() { openDesigner({}, emptyGraph()) }
function edit(row) {
  getDefinition(row.definitionId).then(r => {
    const d = r.data
    openDesigner({ definitionId: d.definitionId, code: d.code, name: d.name, remark: d.remark, status: d.status }, d.graph)
    // 有座標的流程圖（用畫布畫的）預設直接開進階
    if (graph.value.nodes.some(n => n.x != null) && !isLinearGraph()) tab.value = 'flow'
  })
}

function isLinearGraph() { return !!linearSteps(graph.value) }
function opened() { loadOrg() }

// 簽核線 ↔ 流程圖 切換時，雙方共用同一份資料
function onTab(name, old) { if (old === 'flow') canvasRef.value?.read() }
function sync() { if (tab.value === 'flow') canvasRef.value?.read() }

function payload() {
  sync()
  return { definitionId: form.definitionId, code: form.code, name: form.name, remark: form.remark, graph: cleanGraph(graph.value) }
}

async function check() {
  const r = await validateGraph(payload().graph)
  const errs = r.data || []
  const esc = s => String(s).replace(/[<>&]/g, c => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;' }[c]))
  if (errs.length) ElMessageBox.alert('<ul style="margin:0;padding-left:18px">' + errs.map(e => `<li>${esc(e)}</li>`).join('') + '</ul>', '流程圖有問題', { dangerouslyUseHTMLString: true })
  else proxy.$modal.msgSuccess('流程圖檢查通過，可以發布')
}

async function save(publish) {
  if (!form.code || !form.name) return proxy.$modal.msgError('請填流程代碼與名稱')
  saving.value = true
  try {
    const r = await saveDefinition(payload())
    form.definitionId = r.data.definitionId; form.status = '0'
    if (publish) { await publishDefinition(r.data.definitionId); proxy.$modal.msgSuccess('已發布 v' + r.data.version); open.value = false }
    else proxy.$modal.msgSuccess('已儲存草稿 v' + r.data.version)
    getList()
  } finally { saving.value = false }
}

function close() { proxy.$modal.confirm('未儲存的修改會遺失，確定關閉？').then(() => { open.value = false }).catch(() => {}) }

function publishRow(row) {
  proxy.$modal.confirm(`發布「${row.name}」v${row.version}？發布後新的單據使用這個版本。`).then(() => publishDefinition(row.definitionId)).then(() => { proxy.$modal.msgSuccess('已發布'); getList() }).catch(() => {})
}
function remove(row) { proxy.$modal.confirm(`刪除草稿「${row.name}」v${row.version}？`).then(() => delDefinition(row.definitionId)).then(() => { proxy.$modal.msgSuccess('已刪除'); getList() }).catch(() => {}) }

function download(row) {
  exportDefinition(row.definitionId).then(r => {
    const blob = new Blob([JSON.stringify(r.data, null, 2)], { type: 'application/json' })
    const a = document.createElement('a'); a.href = URL.createObjectURL(blob); a.download = `${row.code}.workflow.json`; a.click(); URL.revokeObjectURL(a.href)
  })
}
function setupNotify() {
  proxy.$modal.confirm('建立簽核的預設通知（站內信，會一併啟用站內信通道）：待辦、被退回、轉交、加簽、逾時、結案會通知對應的人。已存在的範本與規則不會改動，可重複執行；建立後可到「通知中心」調整通道（Email、LINE、微信）與對象。').then(() => createDefaultNotifications()).then(r => {
    const d = r.data
    proxy.$modal.msgSuccess(d.templatesAdded + d.rulesAdded === 0 && !d.inAppEnabled ? '都已經建立過了，沒有變更' : `已新增 ${d.templatesAdded} 個範本、${d.rulesAdded} 條規則` + (d.skipped ? `（${d.skipped} 個事件已有規則，略過）` : ''))
  }).catch(() => {})
}
function pickFile() { fileRef.value.click() }
function onFile(e) {
  const f = e.target.files[0]; e.target.value = ''
  if (!f) return
  f.text().then(t => {
    const d = JSON.parse(t)
    if (d.format !== 'markke-workflow/1' || !d.graph) throw new Error('不是本系統匯出的流程檔')
    openDesigner({ code: d.code, name: d.name, remark: d.remark }, d.graph)
    proxy.$modal.msgWarning('已匯入。請確認簽核人的使用者、角色、職務在這個環境存在，再儲存。')
  }).catch(err => proxy.$modal.msgError('匯入失敗：' + err.message))
}

function searchPv(q) { searchUsers(q).then(r => { pvOptions.value = r }) }
function openPreview() { previewRows.value = []; previewOpen.value = true }
async function runPreview() {
  let data = {}
  if (previewData.value.trim()) { try { data = JSON.parse(previewData.value) } catch { return proxy.$modal.msgError('表單資料不是正確的 JSON') } }
  const r = await previewApprovers({ graph: payload().graph, initiatorId: previewUser.value, data })
  previewRows.value = r.data
}

getList()
</script>

<style scoped>
.dlg-head { display: flex; align-items: center; gap: 10px }
.canvas-box { height: calc(100vh - 190px) }
.hint { color: #909399; font-size: 12px; margin-top: 10px }
</style>
<style>
.wf-dialog .el-dialog__body { padding-top: 0 }
</style>
