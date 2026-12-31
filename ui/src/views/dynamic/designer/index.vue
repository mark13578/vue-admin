<template>
  <div class="app-container">
    <el-form :model="query" :inline="true" @submit.prevent>
      <el-form-item label="表單"><el-input v-model="query.name" placeholder="代碼或名稱" clearable style="width: 220px" @keyup.enter="getList" /></el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="getList">搜尋</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" v-hasPermi="['dyn:form:edit']" @click="create">新增表單</el-button></el-col>
      <el-col :span="1.5"><el-button plain icon="Upload" v-hasPermi="['dyn:form:edit']" @click="fileRef.click()">匯入</el-button><input ref="fileRef" type="file" accept=".json" hidden @change="onFile" /></el-col>
    </el-row>

    <el-table v-loading="loading" :data="rows">
      <el-table-column label="代碼" prop="code" min-width="130" />
      <el-table-column label="名稱" prop="name" min-width="140" />
      <el-table-column label="種類" width="90"><template #default="{ row }">{{ KINDS[row.kind] }}</template></el-table-column>
      <el-table-column label="資料表" prop="tableName" min-width="140" />
      <el-table-column label="狀態" width="100" align="center"><template #default="{ row }"><el-tag :type="row.status === '1' ? 'success' : 'warning'">{{ row.status === '1' ? '已發布' : '草稿' }}</el-tag></template></el-table-column>
      <el-table-column label="發布時間" width="150"><template #default="{ row }">{{ fmt(row.publishTime) }}</template></el-table-column>
      <el-table-column label="操作" width="250" align="center">
        <template #default="{ row }">
          <el-button link type="primary" icon="Edit" v-hasPermi="['dyn:form:edit']" @click="edit(row)">設計</el-button>
          <el-button link type="primary" icon="Download" @click="download(row)">匯出</el-button>
          <el-button v-if="row.status !== '1'" link type="success" icon="Promotion" v-hasPermi="['dyn:form:publish']" @click="publishRow(row)">發布</el-button>
          <el-button link type="danger" icon="Delete" v-hasPermi="['dyn:form:remove']" @click="remove(row)">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="query.pageNum" v-model:limit="query.pageSize" @pagination="getList" />

    <el-dialog v-model="open" fullscreen :show-close="false" destroy-on-close class="dyn-dialog">
      <template #header>
        <div class="head">
          <b>{{ form.formId ? '設計表單' : '新增表單' }}</b>
          <span class="sub">{{ def.name || '' }}</span>
          <span style="flex: 1" />
          <el-button icon="CircleCheck" @click="check">檢查</el-button>
          <el-button type="primary" icon="DocumentChecked" :loading="saving" @click="save(false)">儲存草稿</el-button>
          <el-button type="success" icon="Promotion" :loading="saving" v-hasPermi="['dyn:form:publish']" @click="save(true)">儲存並發布</el-button>
          <el-button @click="close">關閉</el-button>
        </div>
      </template>

      <el-tabs v-model="tab">
        <el-tab-pane label="基本設定" name="base">
          <el-form :model="def" label-width="120px" style="max-width: 760px">
            <el-form-item label="表單代碼" required><el-input v-model="def.code" :disabled="published" placeholder="小寫英文開頭，例如 order" maxlength="30" /><div class="hint">也是資料表名稱的一部分（dx_代碼），發布後不能改。</div></el-form-item>
            <el-form-item label="表單名稱" required><el-input v-model="def.name" maxlength="100" /></el-form-item>
            <el-form-item label="種類">
              <el-radio-group v-model="def.kind" :disabled="published">
                <el-radio-button label="single">單表</el-radio-button><el-radio-button label="master">主表（含明細）</el-radio-button><el-radio-button label="detail">明細表</el-radio-button><el-radio-button label="tree">樹表</el-radio-button>
              </el-radio-group>
              <div class="hint">主表可以有多個明細表，儲存時一起存；樹表是上下層的資料（例如分類、組織）。發布後不能改種類。</div>
            </el-form-item>
            <el-form-item v-if="def.kind === 'detail'" label="所屬主表" required>
              <el-select v-model="def.parentCode" placeholder="選擇已發布的主表" style="width: 100%"><el-option v-for="m in masters" :key="m.code" :label="`${m.name}（${m.code}）`" :value="m.code" /></el-select>
            </el-form-item>
            <el-form-item label="標題欄位"><el-select v-model="def.titleField" clearable placeholder="（選填）" style="width: 100%"><el-option v-for="f in def.fields" :key="f.name" :label="f.label || f.name" :value="f.name" /></el-select><div class="hint">樹表的節點名稱、送簽時單據標題用。樹表必填。</div></el-form-item>
            <el-form-item v-if="def.kind !== 'detail'" label="簽核流程">
              <el-select v-model="def.workflowCode" clearable placeholder="不綁定" style="width: 100%"><el-option v-for="w in flows" :key="w.code" :label="`${w.name}（${w.code}）`" :value="w.code" /></el-select>
              <div class="hint">綁定後列表出現「送簽」，送簽後資料鎖定，簽核結束自動回寫狀態。表單欄位可用在流程的條件與「表單欄位指定簽核人」。</div>
            </el-form-item>
            <el-form-item v-if="def.kind !== 'detail'" label="選單位置">
              <el-select v-model="def.menuParentId" clearable placeholder="預設：自訂表單" style="width: 100%"><el-option v-for="m in menuDirs" :key="m.id" :label="m.name" :value="m.id" /></el-select>
              <div class="hint">發布後，這張表單的選單會出現在選定的目錄下；已發布的表單改選後再發布，選單會搬過去。目錄可在「系統管理 → 選單管理」自行新增。</div>
            </el-form-item>
            <el-form-item label="選單圖示"><el-input v-model="def.icon" placeholder="例如 form、list、user" /></el-form-item>
            <el-form-item label="備註"><el-input v-model="def.remark" type="textarea" :rows="2" /></el-form-item>
          </el-form>
        </el-tab-pane>

        <el-tab-pane :label="`欄位（${def.fields.length}）`" name="fields">
          <div class="hint" style="margin-bottom: 8px">已發布的欄位不能改型別；欄位只會新增（資料表不會刪欄位，刪除設計裡的欄位只是不再顯示）。系統會自動加上：編號、建立人、建立時間、修改人、修改時間{{ def.kind === 'tree' ? '、上層' : '' }}{{ def.kind === 'detail' ? '、主表編號' : '' }}。</div>
          <el-table :data="def.fields" border size="small" row-key="name">
            <el-table-column label="欄位名稱" width="130"><template #default="{ row }"><el-input v-model="row.name" :disabled="isPublishedField(row)" placeholder="英文" maxlength="30" /></template></el-table-column>
            <el-table-column label="顯示名稱" width="120"><template #default="{ row }"><el-input v-model="row.label" /></template></el-table-column>
            <el-table-column label="型別" width="120"><template #default="{ row }"><el-select v-model="row.type" :disabled="isPublishedField(row)"><el-option v-for="(l, k) in TYPES" :key="k" :label="l" :value="k" /></el-select></template></el-table-column>
            <el-table-column label="長度／小數／選項" width="150">
              <template #default="{ row }">
                <el-input-number v-if="row.type === 'string'" v-model="row.length" :min="1" :max="2000" controls-position="right" size="small" style="width: 110px" />
                <el-input-number v-else-if="row.type === 'decimal'" v-model="row.scale" :min="0" :max="8" controls-position="right" size="small" style="width: 110px" />
                <el-button v-else-if="row.type === 'select'" size="small" @click="editOptions(row)">選項（{{ row.options?.length || 0 }}）</el-button>
                <el-button v-else-if="row.type === 'file'" size="small" @click="editFile(row)">附件設定</el-button>
                <el-button v-else-if="row.type === 'serial'" size="small" @click="editSerial(row)">{{ row.serial?.pattern || '設定規則' }}</el-button>
                <el-select v-else-if="row.type === 'dict'" v-model="row.dictType" filterable placeholder="字典類型" size="small" style="width: 130px"><el-option v-for="t in dictTypes" :key="t.dictType" :label="`${t.dictName}（${t.dictType}）`" :value="t.dictType" /></el-select>
              </template>
            </el-table-column>
            <el-table-column label="必填" width="60" align="center"><template #default="{ row }"><el-checkbox v-model="row.required" /></template></el-table-column>
            <el-table-column label="唯一" width="60" align="center"><template #default="{ row }"><el-checkbox v-model="row.unique" :disabled="row.type === 'text'" /></template></el-table-column>
            <el-table-column label="列表顯示" width="75" align="center"><template #default="{ row }"><el-checkbox v-model="row.inList" /></template></el-table-column>
            <el-table-column label="搜尋" width="110"><template #default="{ row }"><el-checkbox v-model="row.inSearch" /><el-select v-if="row.inSearch && ['string', 'text', 'int', 'decimal'].includes(row.type)" v-model="row.searchMode" size="small" style="width: 70px; margin-left: 4px"><el-option v-if="row.type === 'string' || row.type === 'text'" label="包含" value="like" /><el-option label="相等" value="eq" /><el-option v-if="row.type === 'int' || row.type === 'decimal'" label="區間" value="range" /></el-select></template></el-table-column>
            <el-table-column label="表單顯示" width="75" align="center"><template #default="{ row }"><el-checkbox v-model="row.inForm" /></template></el-table-column>
            <el-table-column label="唯讀" width="60" align="center"><template #default="{ row }"><el-checkbox v-model="row.readOnly" /></template></el-table-column>
            <el-table-column label="可排序" width="70" align="center"><template #default="{ row }"><el-checkbox v-model="row.sortable" /></template></el-table-column>
            <el-table-column label="預設值" width="110"><template #default="{ row }"><el-input v-model="row.default" /></template></el-table-column>
            <el-table-column label="" width="130" align="center" fixed="right">
              <template #default="{ $index }">
                <el-button link icon="ArrowUp" :disabled="$index === 0" @click="move($index, -1)" /><el-button link icon="ArrowDown" :disabled="$index === def.fields.length - 1" @click="move($index, 1)" />
                <el-button link type="danger" icon="Delete" @click="def.fields.splice($index, 1)" />
              </template>
            </el-table-column>
          </el-table>
          <el-button type="primary" plain icon="Plus" style="margin-top: 10px" @click="addField">新增欄位</el-button>
        </el-tab-pane>

        <el-tab-pane :label="`規則（${def.rules.length}）`" name="rules">
          <div class="hint" style="margin-bottom: 8px">條件成立時自動執行：設定欄位值、擋下儲存並顯示訊息，或發站內信。文字可用「雙大括號包住欄位名」插入欄位值，例如 {&#123;who}&#125;。更複雜的邏輯請寫擴充模組（見文件）。</div>
          <el-card v-for="(r, i) in def.rules" :key="i" shadow="never" style="margin-bottom: 10px">
            <div class="rule-row">
              <el-select v-model="r.on" style="width: 160px"><el-option v-for="(l, k) in ON" :key="k" :label="l" :value="k" /></el-select>
              <el-input v-model="r.name" placeholder="規則名稱" style="width: 180px" />
              <el-select v-model="r.action" style="width: 150px"><el-option label="設定欄位值" value="setField" /><el-option label="擋下儲存" value="reject" :disabled="r.on !== 'beforeSave'" /><el-option label="發站內信" value="notify" /></el-select>
              <span style="flex: 1" /><el-button link type="danger" icon="Delete" @click="def.rules.splice(i, 1)">刪除規則</el-button>
            </div>
            <div class="rule-row"><span class="lbl">當</span>
              <div>
                <div v-for="(c, j) in r.conditions" :key="j" class="rule-row">
                  <el-select v-model="c.field" filterable placeholder="欄位" style="width: 150px"><el-option v-for="f in def.fields" :key="f.name" :label="f.label || f.name" :value="f.name" /></el-select>
                  <el-select v-model="c.op" style="width: 120px"><el-option v-for="o in OPS" :key="o.value" :label="o.label" :value="o.value" /></el-select>
                  <el-input v-if="!['empty', 'notEmpty'].includes(c.op)" v-model="c.value" placeholder="值" style="width: 160px" />
                  <el-button link type="danger" icon="Delete" @click="r.conditions.splice(j, 1)" />
                </div>
                <el-button link type="primary" icon="Plus" @click="r.conditions.push({ field: '', op: 'eq', value: '' })">新增條件</el-button><span class="hint">（不加條件 = 一律執行）</span>
              </div>
            </div>
            <div class="rule-row"><span class="lbl">則</span>
              <template v-if="r.action === 'setField'"><el-select v-model="r.field" filterable placeholder="欄位" style="width: 150px"><el-option v-for="f in def.fields" :key="f.name" :label="f.label || f.name" :value="f.name" /></el-select><span>設為</span><el-input v-model="r.value" placeholder="值；可用雙大括號包欄位名帶入欄位值" style="width: 260px" /></template>
              <template v-else-if="r.action === 'reject'"><el-input v-model="r.message" placeholder="顯示給使用者的訊息" style="width: 420px" /></template>
              <template v-else>
                <el-select v-model="r.userField" clearable filterable placeholder="使用者編號欄位" style="width: 170px"><el-option v-for="f in def.fields.filter(f => ['int', 'user'].includes(f.type))" :key="f.name" :label="f.label || f.name" :value="f.name" /></el-select>
                <span>或使用者編號</span><el-input-number v-model="r.userId" :min="1" controls-position="right" style="width: 120px" />
                <el-input v-model="r.title" placeholder="通知標題" style="width: 220px" /><el-input v-model="r.content" placeholder="內容" style="width: 280px" />
              </template>
            </div>
          </el-card>
          <el-button type="primary" plain icon="Plus" @click="def.rules.push({ on: 'beforeSave', name: '', action: 'setField', conditions: [] })">新增規則</el-button>
        </el-tab-pane>
      </el-tabs>
    </el-dialog>

    <el-dialog v-model="fileOpen" title="附件設定" width="480px" append-to-body>
      <el-form label-width="110px">
        <el-form-item label="允許的副檔名"><el-input v-model="fileRow.accept" placeholder="例如 .pdf,.docx,.xlsx（留空 = 不限）" /></el-form-item>
        <el-form-item label="最多檔案數"><el-input-number v-model="fileRow.maxFiles" :min="1" :max="50" controls-position="right" /></el-form-item>
        <el-form-item label="單檔上限 (MB)"><el-input-number v-model="fileRow.maxFileMb" :min="0" :max="500" controls-position="right" /><span class="hint" style="margin-left: 8px">0 = 用「檔案儲存」設定的上限</span></el-form-item>
        <div class="hint">檔案存放位置（本機、網路路徑、FTP、R2）在「檔案儲存 → 儲存設定」。執行檔與腳本類型一律不允許上傳。</div>
      </el-form>
      <template #footer><el-button type="primary" @click="fileOpen = false">確定</el-button></template>
    </el-dialog>

    <el-dialog v-model="serialOpen" title="單號規則" width="560px" append-to-body>
      <el-form label-width="90px">
        <el-form-item label="規則"><el-input v-model="serialRow.serial.pattern" maxlength="80" placeholder="PO-{yyyyMM}-{0000}" /></el-form-item>
        <el-form-item label="預覽"><b>{{ serialPreview }}</b></el-form-item>
        <el-form-item label="流水號歸零"><el-radio-group v-model="serialRow.serial.reset"><el-radio-button label="none">不歸零</el-radio-button><el-radio-button label="year">每年</el-radio-button><el-radio-button label="month">每月</el-radio-button><el-radio-button label="day">每日</el-radio-button></el-radio-group></el-form-item>
        <div class="hint" style="line-height: 1.8">
          可用代號：<code>{yyyy}</code> <code>{yy}</code> <code>{MM}</code> <code>{dd}</code>（日期，可組合如 <code>{yyyyMM}</code>、<code>{yyMMdd}</code>）、<code>{0000}</code>（流水號，幾個 0 就補幾位，必須有一個）、<code>{field:欄位名}</code>（用欄位的值，且依這個值各自編號，例如各部門各一組）。<br />
          例：<code>PO-{yyyyMM}-{0000}</code>、<code>{field:dept}{yyMM}{000}</code>。單號在新增時自動產生，不能手動填、不能修改，也不會重複使用。
        </div>
      </el-form>
      <template #footer><el-button type="primary" @click="serialOpen = false">確定</el-button></template>
    </el-dialog>

    <el-dialog v-model="optOpen" title="下拉選項" width="480px" append-to-body>
      <div class="hint" style="margin-bottom: 8px">每行一個選項，格式「值=顯示名稱」，例如 A=甲級。只寫一個字就當成值與名稱相同。</div>
      <el-input v-model="optText" type="textarea" :rows="8" />
      <template #footer><el-button @click="optOpen = false">取消</el-button><el-button type="primary" @click="saveOptions">確定</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="DynamicDesigner">
import { ref, reactive, computed, getCurrentInstance } from 'vue'
import { ElMessageBox } from 'element-plus'
import { listForms, getForm, saveForm, validateForm, publishForm, delForm, exportForm, publishedForms, formMenuDirs } from '@/api/dynamic'
import { startable } from '@/api/workflow'
import { optionselect as dictTypeOptions } from '@/api/system/dict/type'

const { proxy } = getCurrentInstance()
const KINDS = { single: '單表', master: '主表', detail: '明細表', tree: '樹表' }
const TYPES = { string: '文字', text: '長文字', int: '整數', decimal: '小數', date: '日期', datetime: '日期時間', bool: '是／否', select: '下拉', dict: '字典', user: '使用者', dept: '部門', serial: '單號', file: '附件' }
const ON = { beforeSave: '儲存前', afterSave: '儲存後', afterApproved: '簽核核准後', afterRejected: '簽核否決後' }
const OPS = [{ value: 'eq', label: '等於' }, { value: 'ne', label: '不等於' }, { value: 'gt', label: '大於' }, { value: 'ge', label: '大於等於' }, { value: 'lt', label: '小於' }, { value: 'le', label: '小於等於' }, { value: 'in', label: '屬於（逗號分隔）' }, { value: 'contains', label: '包含' }, { value: 'empty', label: '是空的' }, { value: 'notEmpty', label: '不是空的' }]

const rows = ref([]); const total = ref(0); const loading = ref(false)
const query = reactive({ pageNum: 1, pageSize: 10, name: '' })
const open = ref(false); const saving = ref(false); const tab = ref('base')
const form = reactive({ formId: null })
const published = ref(false)
const publishedNames = ref(new Set())
const def = ref(blankDef())
const masters = ref([]); const flows = ref([]); const menuDirs = ref([]); const dictTypes = ref([])
const fileRef = ref(null)
const fileOpen = ref(false); const fileRow = ref({})
const serialOpen = ref(false); const serialRow = ref({ serial: {} })
const optOpen = ref(false); const optText = ref(''); let optRow = null

function blankDef() { return { code: '', name: '', kind: 'single', parentCode: null, titleField: null, workflowCode: null, icon: 'form', menuParentId: null, remark: '', fields: [], rules: [] } }
const fmt = v => { if (!v) return ''; const d = new Date(/[zZ]$/.test(v) ? v : v + 'Z'); const z = n => String(n).padStart(2, '0'); return isNaN(d) ? v : `${d.getFullYear()}-${z(d.getMonth() + 1)}-${z(d.getDate())} ${z(d.getHours())}:${z(d.getMinutes())}` }

function getList() { loading.value = true; listForms(query).then(r => { rows.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }

function normalize(d) {
  const x = { ...blankDef(), ...d }
  x.fields = (d.fields || []).map(f => ({ length: 100, scale: 2, required: false, unique: false, inList: true, inSearch: false, searchMode: '', inForm: true, readOnly: false, sortable: false, options: [], ...f }))
  x.rules = (d.rules || []).map(r => ({ conditions: [], ...r }))
  return x
}
async function openDesigner(d, formId, isPub) {
  form.formId = formId; published.value = isPub; def.value = normalize(d); tab.value = 'base'
  publishedNames.value = new Set(isPub ? def.value.fields.map(f => f.name) : [])
  const [m, w] = await Promise.all([publishedForms().then(r => r.data.filter(x => x.kind === 'master')), startable().then(r => r.data).catch(() => [])])
  dictTypes.value = (await dictTypeOptions().catch(() => ({ data: [] }))).data || []
  masters.value = m; flows.value = w; open.value = true
  menuDirs.value = (await formMenuDirs().catch(() => ({ data: [] }))).data
}
function create() { const d = blankDef(); d.fields.push({ name: 'name', label: '名稱', type: 'string', required: true, inList: true, inSearch: true, searchMode: 'like', inForm: true }); d.titleField = 'name'; openDesigner(d, null, false) }
async function edit(row) { const r = (await getForm(row.formId)).data; openDesigner(r.form, r.formId, r.published) }
const isPublishedField = row => published.value && publishedNames.value.has(row.name)
function addField() { def.value.fields.push({ name: '', label: '', type: 'string', length: 100, scale: 2, required: false, unique: false, inList: true, inSearch: false, searchMode: '', inForm: true, readOnly: false, sortable: false, options: [] }) }
function move(i, d) { const a = def.value.fields; [a[i], a[i + d]] = [a[i + d], a[i]] }

function editFile(row) { row.maxFiles ||= 5; row.unique = false; fileRow.value = row; fileOpen.value = true }
function editSerial(row) { row.serial ||= { pattern: '{yyyyMM}-{0000}', reset: 'month' }; row.required = false; row.unique = false; serialRow.value = row; serialOpen.value = true }
const serialPreview = computed(() => {
  const s = serialRow.value.serial || {}; const n = new Date(); const z = (v, l = 2) => String(v).padStart(l, '0')
  const map = { yyyy: n.getFullYear(), yy: z(n.getFullYear() % 100), MM: z(n.getMonth() + 1), dd: z(n.getDate()), yyyyMM: n.getFullYear() + z(n.getMonth() + 1), yyMM: z(n.getFullYear() % 100) + z(n.getMonth() + 1), yyMMdd: z(n.getFullYear() % 100) + z(n.getMonth() + 1) + z(n.getDate()), yyyyMMdd: n.getFullYear() + z(n.getMonth() + 1) + z(n.getDate()) }
  return (s.pattern || '').replace(/\{([^{}]*)\}/g, (m, t) => /^0+$/.test(t) ? z(1, t.length) : /^field:/.test(t) ? '〈' + t.slice(6) + '〉' : (map[t] ?? m))
})
function editOptions(row) { optRow = row; optText.value = (row.options || []).map(o => o.value === o.label ? o.value : `${o.value}=${o.label}`).join('\n'); optOpen.value = true }
function saveOptions() {
  optRow.options = optText.value.split('\n').map(l => l.trim()).filter(Boolean).map(l => { const i = l.indexOf('='); return i < 0 ? { value: l, label: l } : { value: l.slice(0, i).trim(), label: l.slice(i + 1).trim() } })
  optOpen.value = false
}

function payload() {
  const d = JSON.parse(JSON.stringify(def.value))
  for (const f of d.fields) { if (f.type !== 'select') f.options = []; if (f.type !== 'dict') f.dictType = null; if (f.type !== 'serial') f.serial = null; else { f.serial ||= { pattern: '{yyyyMM}-{0000}', reset: 'month' }; f.required = false }; if (!f.inSearch) f.searchMode = ''; else if (!f.searchMode && ['string', 'text'].includes(f.type)) f.searchMode = 'like'; else if (!f.searchMode && ['int', 'decimal', 'select', 'bool', 'dict', 'user', 'dept'].includes(f.type)) f.searchMode = f.type === 'int' || f.type === 'decimal' ? 'range' : 'eq'; if (f.default === '') f.default = null }
  if (d.kind !== 'detail') d.parentCode = null
  if (d.kind === 'detail') d.workflowCode = null
  if (!d.workflowCode) d.workflowCode = null
  if (d.kind === 'detail' || !d.menuParentId) d.menuParentId = null
  return d
}
async function check() {
  const errs = (await validateForm(payload())).data || []
  const esc = s => String(s).replace(/[<>&]/g, c => ({ '<': '&lt;', '>': '&gt;', '&': '&amp;' }[c]))
  if (errs.length) ElMessageBox.alert('<ul style="margin:0;padding-left:18px">' + errs.map(e => `<li>${esc(e)}</li>`).join('') + '</ul>', '設計有問題', { dangerouslyUseHTMLString: true })
  else proxy.$modal.msgSuccess('檢查通過，可以發布')
}
async function save(publish) {
  saving.value = true
  try {
    const r = await saveForm(payload())
    form.formId = r.data.formId
    if (publish) { await publishForm(r.data.formId); proxy.$modal.msgSuccess('已發布，選單已建立（重新整理頁面後出現在「自訂表單」底下）'); open.value = false } else proxy.$modal.msgSuccess('已儲存草稿')
    getList()
  } finally { saving.value = false }
}
function close() { proxy.$modal.confirm('未儲存的修改會遺失，確定關閉？').then(() => { open.value = false }).catch(() => {}) }
function publishRow(row) { proxy.$modal.confirm(`發布「${row.name}」？會建立資料表與選單。`).then(() => publishForm(row.formId)).then(() => { proxy.$modal.msgSuccess('已發布'); getList() }).catch(() => {}) }
async function remove(row) {
  let drop = false
  if (row.status === '1') {
    try { await ElMessageBox.confirm(`刪除「${row.name}」的設計與選單。資料表預設保留（資料不會不見）；要連資料一起刪掉嗎？`, '刪除表單', { distinguishCancelAndClose: true, confirmButtonText: '連資料一起刪除', cancelButtonText: '只刪除設計', type: 'warning' }); drop = true }
    catch (a) { if (a !== 'cancel') return }
  } else { try { await proxy.$modal.confirm(`刪除草稿「${row.name}」？`) } catch { return } }
  await delForm(row.formId, drop); proxy.$modal.msgSuccess('已刪除'); getList()
}
function download(row) {
  exportForm(row.formId).then(r => { const a = document.createElement('a'); a.href = URL.createObjectURL(new Blob([JSON.stringify(r.data, null, 2)], { type: 'application/json' })); a.download = `${row.code}.form.json`; a.click(); URL.revokeObjectURL(a.href) })
}
function onFile(e) {
  const f = e.target.files[0]; e.target.value = ''
  if (!f) return
  f.text().then(t => { const d = JSON.parse(t); if (d.format !== 'markke-form/1' || !d.form) throw new Error('不是本系統匯出的表單檔'); openDesigner(d.form, null, false); proxy.$modal.msgWarning('已匯入，請確認後儲存') }).catch(err => proxy.$modal.msgError('匯入失敗：' + err.message))
}
getList()
</script>

<style scoped>
.head { display: flex; align-items: center; gap: 10px }
.sub { color: #909399 }
.hint { color: #909399; font-size: 12px; line-height: 1.5 }
.rule-row { display: flex; gap: 8px; align-items: center; margin-bottom: 8px; flex-wrap: wrap }
.lbl { width: 24px; color: #909399 }
</style>
