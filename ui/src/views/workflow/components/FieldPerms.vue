<template>
  <div v-if="!code" class="hint">先填流程代碼，才能設定欄位權限。</div>
  <div v-else-if="!forms.length" class="hint">目前沒有「綁定這個流程」的自訂表單。到「自訂表單 → 表單設計」把表單的簽核流程選成「{{ code }}」並發布後，這裡就會列出欄位。</div>
  <div v-else>
    <div class="hint" style="margin-bottom: 6px">沒設定的欄位預設「唯讀」。簽核人只能改「可編輯」「必填」的欄位；「必填」沒填不能同意；「隱藏」的欄位這一關看不到。</div>
    <div v-for="f in forms" :key="f.code" style="margin-bottom: 10px">
      <b>{{ f.name }}（{{ f.code }}）</b>
      <el-table :data="rowsOf(f)" size="small" border style="margin-top: 4px">
        <el-table-column label="欄位" min-width="150"><template #default="{ row }">{{ row.label }}</template></el-table-column>
        <el-table-column label="這一關" width="130">
          <template #default="{ row }">
            <el-select :model-value="modeOf(f.code, row.path)" size="small" @update:model-value="v => setMode(f.code, row.path, v)">
              <el-option label="唯讀" value="readonly" /><el-option label="可編輯" value="edit" /><el-option label="必填" value="required" /><el-option label="隱藏" value="hidden" />
            </el-select>
          </template>
        </el-table-column>
      </el-table>
      <div v-for="d in f.details" :key="d.code" style="margin-top: 4px">
        明細「{{ d.name }}」：
        <el-checkbox :model-value="dperm(f.code, d.code).canAdd" @update:model-value="v => setDetail(f.code, d.code, 'canAdd', v)">可新增列</el-checkbox>
        <el-checkbox :model-value="dperm(f.code, d.code).canDelete" @update:model-value="v => setDetail(f.code, d.code, 'canDelete', v)">可刪除列</el-checkbox>
      </div>
    </div>
  </div>
</template>

<script setup>
import { ref, inject, watch } from 'vue'
import { taskForms } from '@/api/dynamic'

const props = defineProps({ node: { type: Object, required: true } })
const wfCode = inject('wfCode', ref(''))
const code = wfCode
const forms = ref([])

watch(code, async c => { forms.value = c ? ((await taskForms(c).catch(() => ({ data: [] }))).data || []) : [] }, { immediate: true })

const rowsOf = f => [
  ...f.fields.map(x => ({ path: x.name, label: x.label || x.name })),
  ...f.details.flatMap(d => d.fields.map(x => ({ path: d.code + '.' + x.name, label: `${d.name}・${x.label || x.name}` })))
]
const list = () => (props.node.fieldPerms ||= [])
const modeOf = (form, path) => list().find(p => p.form === form && p.field === path)?.mode || 'readonly'
function setMode(form, path, mode) {
  const l = list(); const i = l.findIndex(p => p.form === form && p.field === path)
  if (mode === 'readonly') { if (i >= 0) l.splice(i, 1); return }
  if (i >= 0) l[i].mode = mode; else l.push({ form, field: path, mode })
}
const dlist = () => (props.node.detailPerms ||= [])
const dperm = (form, detail) => dlist().find(p => p.form === form && p.detail === detail) || { canAdd: false, canDelete: false }
function setDetail(form, detail, key, v) {
  const l = dlist(); let p = l.find(x => x.form === form && x.detail === detail)
  if (!p) { p = { form, detail, canAdd: false, canDelete: false }; l.push(p) }
  p[key] = v
  if (!p.canAdd && !p.canDelete) l.splice(l.indexOf(p), 1)
}
</script>

<style scoped>
.hint { color: #909399; font-size: 12px; line-height: 1.5 }
</style>
