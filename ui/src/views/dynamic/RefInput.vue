<template>
  <el-select v-if="field.type === 'dict'" :model-value="modelValue" clearable filterable :disabled="field.readOnly" style="width: 100%" @update:model-value="v => emit('update:modelValue', v ?? undefined)">
    <el-option v-for="o in dictOptions" :key="o.value" :label="o.label" :value="o.value" />
  </el-select>
  <el-tree-select v-else-if="field.type === 'dept'" :model-value="modelValue" :data="deptTree" node-key="id" :props="{ label: 'name', children: 'children' }" clearable check-strictly default-expand-all :disabled="field.readOnly" style="width: 100%" @update:model-value="v => emit('update:modelValue', v ?? undefined)" />
  <el-select v-else :model-value="modelValue" clearable filterable remote reserve-keyword :remote-method="searchUsers" :loading="loading" :disabled="field.readOnly" placeholder="輸入帳號或姓名搜尋" style="width: 100%" @focus="searchUsers('')" @update:model-value="v => emit('update:modelValue', v ?? undefined)">
    <el-option v-for="u in users" :key="u.id" :label="u.name || u.account" :value="u.id"><span>{{ u.name }}</span><span style="color: #909399; margin-left: 8px">{{ u.account }}</span></el-option>
  </el-select>
</template>

<script setup>
import { ref, watch } from 'vue'
import { refDict, refUser, refDept } from '@/api/dynamic'

const props = defineProps({ modelValue: [String, Number], field: { type: Object, required: true }, label: String })
const emit = defineEmits(['update:modelValue'])

const dictOptions = ref([]); const deptTree = ref([]); const users = ref([]); const loading = ref(false)

// 字典與部門選項各欄位只載一次
const cache = RefInput_cache()
function RefInput_cache() { return (window.__dynRefCache ||= { dict: {}, dept: null }) }

async function init() {
  const f = props.field
  if (f.type === 'dict') dictOptions.value = await (cache.dict[f.dictType] ||= refDict(f.dictType).then(r => r.data))
  else if (f.type === 'dept') {
    const flat = await (cache.dept ||= refDept().then(r => r.data))
    const map = {}; const roots = []
    flat.forEach(d => map[d.id] = { ...d, children: [] })
    flat.forEach(d => (map[d.parentId] ? map[d.parentId].children.push(map[d.id]) : roots.push(map[d.id])))
    deptTree.value = roots
  } else if (props.modelValue) users.value = [{ id: props.modelValue, name: props.label || String(props.modelValue), account: '' }]
}
async function searchUsers(q) {
  loading.value = true
  try {
    const list = (await refUser(q)).data
    const cur = props.modelValue && !list.some(u => u.id === props.modelValue) ? users.value.filter(u => u.id === props.modelValue) : []
    users.value = [...cur, ...list]
  } finally { loading.value = false }
}
watch(() => props.field.dictType, init)
init()
</script>
