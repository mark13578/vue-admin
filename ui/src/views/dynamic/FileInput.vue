<template>
  <div class="fi">
    <div v-for="f in files" :key="f.id" class="item">
      <el-link type="primary" underline="never" icon="Document" @click="download(f)">{{ f.name }}</el-link>
      <span class="size">{{ size(f.size) }}</span>
      <el-button v-if="editable" link type="danger" icon="Delete" @click="remove(f)" />
    </div>
    <span v-if="!files.length && !editable" class="none">—</span>
    <el-upload v-if="editable && files.length < (field.maxFiles || 5)" :show-file-list="false" :http-request="upload" :accept="field.accept || ''" :disabled="busy" multiple :limit="(field.maxFiles || 5) - files.length" :on-exceed="() => $modal.msgWarning('超過檔案數上限')">
      <el-button size="small" icon="Upload" :loading="busy">上傳檔案</el-button>
      <template #tip><span class="tip">{{ field.accept ? '限 ' + field.accept : '' }}　最多 {{ field.maxFiles || 5 }} 個</span></template>
    </el-upload>
  </div>
</template>

<script setup>
import { ref, watch, getCurrentInstance } from 'vue'
import { saveAs } from 'file-saver'
import { uploadFile, downloadFile } from '@/api/dynamic'

// modelValue：檔案編號，逗號分隔；initial：既有檔案資訊 [{id,name,size}]（從資料的 欄位名__files 來）
const props = defineProps({ modelValue: String, field: { type: Object, required: true }, scope: { type: String, required: true }, initial: { type: Array, default: () => [] }, editable: Boolean })
const emit = defineEmits(['update:modelValue'])
const { proxy } = getCurrentInstance()
const files = ref([]); const busy = ref(false)

watch(() => props.initial, v => { const ids = (props.modelValue || '').split(',').filter(Boolean).map(Number); files.value = (v || []).filter(f => ids.includes(f.id)).concat(files.value.filter(f => ids.includes(f.id) && !(v || []).some(x => x.id === f.id))) }, { immediate: true })
const sync = () => emit('update:modelValue', files.value.map(f => f.id).join(',') || undefined)

async function upload({ file }) {
  busy.value = true
  try {
    const r = (await uploadFile(props.scope, file)).data
    files.value.push({ id: r.fileId, name: r.fileName, size: r.size }); sync()
  } finally { busy.value = false }
}
function remove(f) { files.value = files.value.filter(x => x.id !== f.id); sync() }
async function download(f) { const blob = await downloadFile(f.id); saveAs(new Blob([blob]), f.name) }
const size = n => n > 1048576 ? (n / 1048576).toFixed(1) + ' MB' : Math.max(1, Math.round(n / 1024)) + ' KB'
</script>

<style scoped>
.fi { width: 100% }
.item { display: flex; align-items: center; gap: 8px; line-height: 28px }
.size { color: #909399; font-size: 12px }
.none { color: #c0c4cc }
.tip { color: #909399; font-size: 12px; margin-left: 8px }
</style>
