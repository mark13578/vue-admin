<template>
  <div v-if="v" v-loading="loading" class="tf">
    <el-divider content-position="left">{{ v.form.name }}<span v-if="v.nodeName" class="sub">・目前關卡：{{ v.nodeName }}</span></el-divider>
    <el-form label-width="110px" size="default" @submit.prevent>
      <el-form-item v-for="f in fields" :key="f.name" :label="f.label" :required="v.perms[f.name] === 'required'">
        <template v-if="canEdit(f.name)">
          <el-input v-if="f.type === 'string'" v-model="model[f.name]" :maxlength="f.length" />
          <el-input v-else-if="f.type === 'text'" v-model="model[f.name]" type="textarea" :rows="3" />
          <el-input-number v-else-if="f.type === 'int'" v-model="model[f.name]" :precision="0" controls-position="right" />
          <el-input-number v-else-if="f.type === 'decimal'" v-model="model[f.name]" :precision="f.scale" controls-position="right" />
          <el-date-picker v-else-if="f.type === 'date'" v-model="model[f.name]" type="date" value-format="YYYY-MM-DD" />
          <el-date-picker v-else-if="f.type === 'datetime'" v-model="model[f.name]" type="datetime" value-format="YYYY-MM-DD HH:mm:ss" />
          <el-switch v-else-if="f.type === 'bool'" v-model="model[f.name]" />
          <ref-input v-else-if="['dict', 'user', 'dept'].includes(f.type)" v-model="model[f.name]" :field="f" :label="v.row[f.name + '__label']" />
          <file-input v-else-if="f.type === 'file'" v-model="model[f.name]" :field="f" :scope="'dyn:' + v.code" :initial="v.row[f.name + '__files']" editable />
          <el-select v-else-if="f.type === 'select'" v-model="model[f.name]" clearable style="width: 240px"><el-option v-for="o in f.options" :key="o.value" :label="o.label" :value="o.value" /></el-select>
        </template>
        <file-input v-else-if="f.type === 'file'" :model-value="v.row[f.name]" :field="f" :scope="'dyn:' + v.code" :initial="v.row[f.name + '__files']" />
        <span v-else class="ro">{{ show(f, v.row) }}</span>
      </el-form-item>

      <div v-for="d in v.details" :key="d.code" style="margin-bottom: 10px">
        <div class="dh">{{ d.name }}</div>
        <el-table :data="lines[d.code]" size="small" border>
          <el-table-column v-for="f in dFields(d)" :key="f.name" :label="f.label + (v.perms[d.code + '.' + f.name] === 'required' ? ' *' : '')" min-width="110">
            <template #default="{ row }">
              <template v-if="canEdit(d.code + '.' + f.name) && (row.id || perm(d).canAdd)">
                <el-input v-if="f.type === 'string' || f.type === 'text'" v-model="row[f.name]" />
                <el-input-number v-else-if="f.type === 'int' || f.type === 'decimal'" v-model="row[f.name]" :precision="f.type === 'int' ? 0 : f.scale" controls-position="right" style="width: 100%" />
                <el-date-picker v-else-if="f.type === 'date'" v-model="row[f.name]" type="date" value-format="YYYY-MM-DD" style="width: 100%" />
                <el-switch v-else-if="f.type === 'bool'" v-model="row[f.name]" />
                <ref-input v-else-if="['dict', 'user', 'dept'].includes(f.type)" v-model="row[f.name]" :field="f" :label="row[f.name + '__label']" />
                <el-select v-else-if="f.type === 'select'" v-model="row[f.name]" clearable style="width: 100%"><el-option v-for="o in f.options" :key="o.value" :label="o.label" :value="o.value" /></el-select>
                <el-input v-else v-model="row[f.name]" />
              </template>
              <span v-else>{{ show(f, row) }}</span>
            </template>
          </el-table-column>
          <el-table-column v-if="perm(d).canDelete" label="" width="60" align="center"><template #default="{ $index }"><el-button link type="danger" icon="Delete" @click="lines[d.code].splice($index, 1)" /></template></el-table-column>
        </el-table>
        <el-button v-if="perm(d).canAdd" link type="primary" icon="Plus" @click="lines[d.code].push({})">新增一列</el-button>
      </div>
    </el-form>
    <div v-if="v.editable" class="bar"><el-button type="primary" plain :loading="busy" @click="save">儲存表單修改</el-button><span class="sub">同意前會自動儲存</span></div>
  </div>
</template>

<script setup>
import { ref, reactive, computed, watch, getCurrentInstance } from 'vue'
import RefInput from './RefInput.vue'
import FileInput from './FileInput.vue'
import { instanceForm, saveTaskForm } from '@/api/dynamic'

const props = defineProps({ instanceId: { type: Number, required: true } })
const emit = defineEmits(['loaded'])
const { proxy } = getCurrentInstance()
const v = ref(null); const loading = ref(false); const busy = ref(false)
const model = reactive({}); const lines = reactive({})
let original = ''

const fields = computed(() => (v.value?.form.fields || []).filter(f => v.value.perms[f.name] !== 'hidden' && (f.inForm || f.inList)))
const dFields = d => d.fields.filter(f => v.value.perms[d.code + '.' + f.name] !== 'hidden' && (f.inForm || f.inList))
const canEdit = key => v.value?.editable && ['edit', 'required'].includes(v.value.perms[key])
const perm = d => v.value.detailPerms[d.code] || { canAdd: false, canDelete: false }

function show(f, row) {
  const x = row[f.name]
  if (x === null || x === undefined || x === '') return '—'
  if (['dict', 'user', 'dept'].includes(f.type)) return row[f.name + '__label'] ?? x
  if (f.type === 'bool') return x ? '是' : '否'
  if (f.type === 'select') return f.options.find(o => o.value === x)?.label ?? x
  return x
}
const snapshot = () => JSON.stringify({ m: model, l: lines })

async function load() {
  loading.value = true
  try {
    const r = (await instanceForm(props.instanceId)).data
    v.value = r
    Object.keys(model).forEach(k => delete model[k]); Object.keys(lines).forEach(k => delete lines[k])
    if (r) {
      for (const f of r.form.fields) if (r.row[f.name] !== undefined) model[f.name] = r.row[f.name]
      for (const d of r.details) lines[d.code] = JSON.parse(JSON.stringify(r.row.details?.[d.code] || []))
      original = snapshot()
    }
    emit('loaded', r)
  } finally { loading.value = false }
}
const dirty = () => !!v.value?.editable && snapshot() !== original

async function save() {
  busy.value = true
  try {
    const body = { ...model, details: { ...lines } }
    await saveTaskForm(v.value.taskId, body)
    proxy.$modal.msgSuccess('已儲存')
    await load()
  } finally { busy.value = false }
}
/** 同意前呼叫：有改動就先存。 */
async function saveIfDirty() { if (dirty()) await save() }

watch(() => props.instanceId, load, { immediate: true })
defineExpose({ saveIfDirty, reload: load, dirty })
</script>

<style scoped>
.sub { color: #909399; font-size: 12px; margin-left: 6px }
.ro { color: #303133 }
.dh { font-weight: 600; margin: 4px 0 }
.bar { margin: 6px 0 0 110px }
</style>
