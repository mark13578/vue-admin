<template>
  <div class="app-container" v-loading="!meta">
    <template v-if="meta">
      <el-form v-if="searchFields.length" :model="query" :inline="true" @submit.prevent>
        <el-form-item v-for="f in searchFields" :key="f.name" :label="f.label">
          <template v-if="isRange(f)">
            <el-date-picker v-if="f.type === 'date' || f.type === 'datetime'" v-model="query[f.name + '_from']" type="date" value-format="YYYY-MM-DD" placeholder="起" style="width: 140px" />
            <el-input v-else v-model="query[f.name + '_from']" placeholder="起" style="width: 90px" />
            <span style="margin: 0 6px">～</span>
            <el-date-picker v-if="f.type === 'date' || f.type === 'datetime'" v-model="query[f.name + '_to']" type="date" value-format="YYYY-MM-DD" placeholder="迄" style="width: 140px" />
            <el-input v-else v-model="query[f.name + '_to']" placeholder="迄" style="width: 90px" />
          </template>
          <el-select v-else-if="f.type === 'select'" v-model="query[f.name]" clearable placeholder="全部" style="width: 150px"><el-option v-for="o in f.options" :key="o.value" :label="o.label" :value="o.value" /></el-select>
          <el-select v-else-if="f.type === 'bool'" v-model="query[f.name]" clearable placeholder="全部" style="width: 110px"><el-option label="是" value="true" /><el-option label="否" value="false" /></el-select>
          <div v-else-if="['dict', 'user', 'dept'].includes(f.type)" style="width: 180px"><ref-input v-model="query[f.name]" :field="{ ...f, readOnly: false }" /></div>
          <el-input v-else v-model="query[f.name]" clearable style="width: 180px" @keyup.enter="getList" />
        </el-form-item>
        <el-form-item><el-button type="primary" icon="Search" @click="search">搜尋</el-button><el-button icon="Refresh" @click="reset">重置</el-button></el-form-item>
      </el-form>

      <el-row :gutter="10" class="mb8">
        <el-col :span="1.5"><el-button type="primary" plain icon="Plus" v-hasPermi="[p('add')]" @click="openAdd(0)">新增</el-button></el-col>
        <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="!selected.length" v-hasPermi="[p('remove')]" @click="remove(selected)">刪除</el-button></el-col>
        <el-col v-if="!isTree && def.kind !== 'detail'" :span="1.5"><el-button type="warning" plain icon="Download" v-hasPermi="[p('export')]" @click="exportData">匯出</el-button></el-col>
        <el-col v-if="!isTree && def.kind !== 'detail'" :span="1.5"><el-button type="info" plain icon="Upload" v-hasPermi="[p('import')]" @click="importRef.open()">匯入</el-button></el-col>
      </el-row>

      <el-table v-loading="loading" :data="tableData" row-key="id" :tree-props="{ children: 'children' }" default-expand-all @selection-change="s => selected = s.map(r => r.id)" @sort-change="onSort">
        <el-table-column v-if="!isTree" type="selection" width="50" />
        <el-table-column v-for="f in listFields" :key="f.name" :label="f.label" :prop="f.name" :min-width="f.width || 120" :sortable="f.sortable ? 'custom' : false" show-overflow-tooltip>
          <template #default="{ row }"><file-input v-if="f.type === 'file'" :model-value="row[f.name]" :field="f" :scope="'dyn:' + code" :initial="row[f.name + '__files']" /><template v-else>{{ show(f, row[f.name], row) }}</template></template>
        </el-table-column>
        <el-table-column v-if="def.workflowCode" label="簽核狀態" width="110"><template #default="{ row }"><el-tag v-if="row.wf_status" :type="wfTag(row.wf_status)">{{ WF[row.wf_status] || row.wf_status }}</el-tag><span v-else style="color: #c0c4cc">未送簽</span></template></el-table-column>
        <el-table-column label="建立時間" width="150"><template #default="{ row }">{{ fmt(row.create_time) }}</template></el-table-column>
        <el-table-column label="操作" :width="opWidth" align="center" fixed="right">
          <template #default="{ row }">
            <el-button link type="primary" icon="Edit" :disabled="locked(row)" v-hasPermi="[p('edit')]" @click="openEdit(row)">修改</el-button>
            <el-button v-if="isTree" link type="primary" icon="Plus" v-hasPermi="[p('add')]" @click="openAdd(row.id)">新增下級</el-button>
            <el-button v-if="def.workflowCode && !locked(row)" link type="success" icon="Promotion" v-hasPermi="[p('submit')]" @click="submit(row)">送簽</el-button>
            <el-button v-for="a in actions" :key="a.key" link :type="a.type || 'primary'" v-hasPermi="[p('action')]" @click="runAction(a, row)">{{ a.label }}</el-button>
            <el-button link icon="Clock" @click="openChanges(row)">紀錄</el-button>
            <el-button link type="danger" icon="Delete" :disabled="locked(row)" v-hasPermi="[p('remove')]" @click="remove([row.id])">刪除</el-button>
          </template>
        </el-table-column>
      </el-table>
      <pagination v-show="!isTree && total > 0" :total="total" v-model:page="query.pageNum" v-model:limit="query.pageSize" @pagination="getList" />

      <excel-import-dialog ref="importRef" :title="def.name + '匯入'" :action="`/dyn/data/${code}/importData`" :template-action="`/dyn/data/${code}/importTemplate`" :template-file-name="code + '_template'" update-support-label="已存在（依「唯一」欄位）的資料就更新" @success="getList" />
      <el-dialog v-model="logOpen" title="修改紀錄" width="860px" append-to-body>
        <el-table :data="logs" size="small" max-height="460">
          <el-table-column label="時間" width="140"><template #default="{ row }">{{ fmt(row.changeTime) }}</template></el-table-column>
          <el-table-column label="人員" prop="userName" width="90" />
          <el-table-column label="來源" width="120"><template #default="{ row }">{{ { create: '建立', edit: '修改', task: '簽核關卡', delete: '刪除' }[row.source] }}{{ row.nodeName ? '：' + row.nodeName : '' }}</template></el-table-column>
          <el-table-column label="欄位" prop="fieldLabel" min-width="120" />
          <el-table-column label="舊值" prop="oldValue" min-width="120" show-overflow-tooltip />
          <el-table-column label="新值" prop="newValue" min-width="120" show-overflow-tooltip />
        </el-table>
      </el-dialog>
      <el-dialog v-model="open" :title="(form.id ? '修改' : '新增') + def.name" :width="meta.details.length ? '900px' : '600px'" append-to-body destroy-on-close>
        <el-form ref="formRef" :model="form" :rules="rules" label-width="110px">
          <el-form-item v-if="isTree" label="上層"><el-tree-select v-model="form.parentId" :data="treeOptions" node-key="id" :props="{ label: 'label', children: 'children' }" check-strictly default-expand-all style="width: 100%" /></el-form-item>
          <el-form-item v-for="f in formFields" :key="f.name" :label="f.label" :prop="f.name">
            <el-input v-if="f.type === 'string'" v-model="form[f.name]" :maxlength="f.length" :disabled="f.readOnly" />
            <el-input v-else-if="f.type === 'text'" v-model="form[f.name]" type="textarea" :rows="3" :disabled="f.readOnly" />
            <el-input-number v-else-if="f.type === 'int'" v-model="form[f.name]" :precision="0" :disabled="f.readOnly" controls-position="right" style="width: 200px" />
            <el-input-number v-else-if="f.type === 'decimal'" v-model="form[f.name]" :precision="f.scale" :disabled="f.readOnly" controls-position="right" style="width: 200px" />
            <el-date-picker v-else-if="f.type === 'date'" v-model="form[f.name]" type="date" value-format="YYYY-MM-DD" :disabled="f.readOnly" />
            <el-date-picker v-else-if="f.type === 'datetime'" v-model="form[f.name]" type="datetime" value-format="YYYY-MM-DD HH:mm:ss" :disabled="f.readOnly" />
            <el-switch v-else-if="f.type === 'bool'" v-model="form[f.name]" :disabled="f.readOnly" />
            <ref-input v-else-if="['dict', 'user', 'dept'].includes(f.type)" v-model="form[f.name]" :field="f" :label="form[f.name + '__label']" />
            <file-input v-else-if="f.type === 'file'" v-model="form[f.name]" :field="f" :scope="'dyn:' + code" :initial="form[f.name + '__files']" editable />
            <span v-else-if="f.type === 'serial'" style="color: #909399">{{ form[f.name] || '儲存後自動產生' }}</span>
            <el-select v-else-if="f.type === 'select'" v-model="form[f.name]" clearable :disabled="f.readOnly" style="width: 240px"><el-option v-for="o in f.options" :key="o.value" :label="o.label" :value="o.value" /></el-select>
          </el-form-item>

          <el-divider v-for="d in meta.details" :key="'t' + d.code" content-position="left">{{ d.name }}</el-divider>
          <div v-for="d in meta.details" :key="d.code" style="margin-bottom: 12px">
            <el-table :data="form.details[d.code]" size="small" border>
              <el-table-column v-for="f in d.fields.filter(x => x.inForm && !x.readOnly)" :key="f.name" :label="f.label + (f.required ? ' *' : '')" :min-width="f.type === 'text' || f.type === 'string' ? 140 : 110">
                <template #default="{ row }">
                  <el-input v-if="f.type === 'string' || f.type === 'text'" v-model="row[f.name]" :maxlength="f.length" />
                  <el-input-number v-else-if="f.type === 'int' || f.type === 'decimal'" v-model="row[f.name]" :precision="f.type === 'int' ? 0 : f.scale" controls-position="right" style="width: 100%" />
                  <el-date-picker v-else-if="f.type === 'date'" v-model="row[f.name]" type="date" value-format="YYYY-MM-DD" style="width: 100%" />
                  <el-date-picker v-else-if="f.type === 'datetime'" v-model="row[f.name]" type="datetime" value-format="YYYY-MM-DD HH:mm:ss" style="width: 100%" />
                  <el-switch v-else-if="f.type === 'bool'" v-model="row[f.name]" />
                  <ref-input v-else-if="['dict', 'user', 'dept'].includes(f.type)" v-model="row[f.name]" :field="f" :label="row[f.name + '__label']" />
                  <el-select v-else-if="f.type === 'select'" v-model="row[f.name]" clearable style="width: 100%"><el-option v-for="o in f.options" :key="o.value" :label="o.label" :value="o.value" /></el-select>
                </template>
              </el-table-column>
              <el-table-column label="" width="60" align="center"><template #default="{ $index }"><el-button link type="danger" icon="Delete" @click="form.details[d.code].splice($index, 1)" /></template></el-table-column>
            </el-table>
            <el-button link type="primary" icon="Plus" @click="form.details[d.code].push(blank(d))">新增一列</el-button>
          </div>
        </el-form>
        <template #footer><el-button @click="open = false">取消</el-button><el-button type="primary" :loading="busy" @click="save">確定</el-button></template>
      </el-dialog>
    </template>
  </div>
</template>

<script setup name="DynamicPage">
import { ref, reactive, computed, watch, getCurrentInstance } from 'vue'
import { useRoute } from 'vue-router'
import { dyn, formChanges } from '@/api/dynamic'
import RefInput from './RefInput.vue'
import FileInput from './FileInput.vue'

const { proxy } = getCurrentInstance()
const route = useRoute()
const code = computed(() => route.query.code)
const api = computed(() => dyn(code.value))
const meta = ref(null); const rows = ref([]); const total = ref(0); const loading = ref(false)
const query = reactive({ pageNum: 1, pageSize: 10 })
const selected = ref([]); const open = ref(false); const busy = ref(false); const formRef = ref(null)
const form = ref({ details: {} })
const sort = ref({})
const importRef = ref(null)
const logOpen = ref(false); const logs = ref([])
async function openChanges(row) { logs.value = (await formChanges(code.value, row.id)).data; logOpen.value = true }

const WF = { running: '簽核中', approved: '已核准', rejected: '已否決', withdrawn: '已撤回', returned: '被退回', paused: '暫停' }
const wfTag = s => ({ running: 'primary', approved: 'success', rejected: 'danger', withdrawn: 'info', returned: 'warning', paused: 'danger' }[s] || 'info')
const p = a => `dyn:${code.value}:${a}`

const def = computed(() => meta.value?.form || {})
const actions = computed(() => meta.value?.actions || [])
const isTree = computed(() => def.value.kind === 'tree')
const listFields = computed(() => (def.value.fields || []).filter(f => f.inList))
const searchFields = computed(() => (def.value.fields || []).filter(f => f.inSearch))
const formFields = computed(() => (def.value.fields || []).filter(f => f.inForm))
const opWidth = computed(() => 150 + (isTree.value ? 80 : 0) + (def.value.workflowCode ? 70 : 0) + actions.value.length * 70)
const isRange = f => f.searchMode === 'range' || (!f.searchMode && (f.type === 'date' || f.type === 'datetime'))
const locked = row => !!def.value.workflowCode && !!row.wf_status && !['rejected', 'withdrawn'].includes(row.wf_status)

const rules = computed(() => Object.fromEntries(formFields.value.filter(f => f.required && !f.readOnly).map(f => [f.name, [{ required: true, message: f.label + '必填', trigger: ['blur', 'change'] }]])))

function show(f, v, row) {
  if (v === null || v === undefined || v === '') return ''
  if (f.type === 'bool') return v ? '是' : '否'
  if (['dict', 'user', 'dept'].includes(f.type)) return row?.[f.name + '__label'] ?? v
  if (f.type === 'select') return f.options.find(o => o.value === v)?.label ?? v
  return v
}
// 系統時間是 UTC，轉成本機時間
function fmt(v) {
  if (!v) return ''
  const d = new Date(v); if (isNaN(d)) return v
  const z = n => String(n).padStart(2, '0')
  return `${d.getFullYear()}-${z(d.getMonth() + 1)}-${z(d.getDate())} ${z(d.getHours())}:${z(d.getMinutes())}`
}

const tableData = computed(() => isTree.value ? proxy.handleTree(JSON.parse(JSON.stringify(rows.value)), 'id', 'parent_id') : rows.value)
const treeOptions = computed(() => {
  const titleField = def.value.titleField
  const nodes = rows.value.filter(r => r.id !== form.value.id).map(r => ({ id: r.id, parent_id: r.parent_id, label: r[titleField] }))
  return [{ id: 0, label: '（最上層）', children: proxy.handleTree(nodes, 'id', 'parent_id') }]
})

async function load() {
  meta.value = null; rows.value = []; selected.value = []
  Object.keys(query).forEach(k => { if (!['pageNum', 'pageSize'].includes(k)) delete query[k] })
  query.pageNum = 1
  meta.value = (await api.value.meta()).data
  getList()
}
function getList() {
  loading.value = true
  api.value.list({ ...clean(query), ...sort.value }).then(r => { rows.value = r.rows; total.value = r.total }).finally(() => loading.value = false)
}
const clean = q => Object.fromEntries(Object.entries(q).filter(([, v]) => v !== '' && v !== null && v !== undefined))
function exportData() { proxy.download(`/dyn/data/${code.value}/export`, { ...clean(query), ...sort.value, pageNum: undefined, pageSize: undefined }, `${code.value}_${Date.now()}.xlsx`) }
function search() { query.pageNum = 1; getList() }
function reset() { Object.keys(query).forEach(k => { if (!['pageNum', 'pageSize'].includes(k)) delete query[k] }); search() }
function onSort({ prop, order }) { sort.value = order ? { orderBy: prop, isAsc: order === 'ascending' } : {}; getList() }

const blank = d => Object.fromEntries(d.fields.filter(f => f.inForm && !f.readOnly).map(f => [f.name, f.type === 'bool' ? false : f.default ?? undefined]))
function openAdd(parentId) {
  const f = { details: {} }
  for (const x of formFields.value) f[x.name] = x.type === 'bool' ? (x.default === 'true') : (x.type === 'int' || x.type === 'decimal') && x.default ? Number(x.default) : x.default ?? undefined
  if (isTree.value) f.parentId = parentId || 0
  for (const d of meta.value.details) f.details[d.code] = []
  form.value = f; open.value = true
}
async function openEdit(row) {
  const r = (await api.value.get(row.id)).data
  const f = { id: r.id, details: {} }
  for (const x of formFields.value) { f[x.name] = r[x.name] ?? undefined; if (r[x.name + '__label']) f[x.name + '__label'] = r[x.name + '__label']; if (r[x.name + '__files']) f[x.name + '__files'] = r[x.name + '__files'] }
  if (isTree.value) f.parentId = r.parent_id || 0
  for (const d of meta.value.details) f.details[d.code] = (r.details?.[d.code] || []).map(line => Object.fromEntries(d.fields.filter(x => x.inForm && !x.readOnly).flatMap(x => [[x.name, line[x.name] ?? undefined], [x.name + '__label', line[x.name + '__label']]])))
  form.value = f; open.value = true
}
async function save() {
  await formRef.value.validate()
  busy.value = true
  const body = { ...form.value }; const id = body.id; delete body.id
  try {
    await (id ? api.value.update(id, body) : api.value.add(body))
    proxy.$modal.msgSuccess('已儲存'); open.value = false; getList()
  } finally { busy.value = false }
}
function remove(ids) { proxy.$modal.confirm(`確定刪除選取的 ${ids.length} 筆資料？`).then(() => api.value.remove(ids.join(','))).then(() => { proxy.$modal.msgSuccess('已刪除'); getList() }).catch(() => {}) }
function submit(row) { proxy.$modal.confirm('送簽後資料會被鎖定，簽核結束前不能修改，確定送簽？').then(() => api.value.submit(row.id)).then(() => { proxy.$modal.msgSuccess('已送簽'); getList() }).catch(() => {}) }
async function runAction(a, row) {
  if (a.confirm) { try { await proxy.$modal.confirm(a.confirm) } catch { return } }
  const r = await api.value.action(row.id, a.key)
  proxy.$modal.msgSuccess(typeof r.data === 'string' && r.data ? r.data : '已執行'); getList()
}

watch(code, c => { if (c) load() }, { immediate: true })
</script>
