<template>
  <div class="app-container">
    <el-empty v-if="!loading && !flows.length" description="目前沒有可發起的流程（需要管理員先到「流程管理」發布流程）" />
    <el-row :gutter="16" v-loading="loading">
      <el-col v-for="f in flows" :key="f.code" :xs="24" :sm="12" :md="8" :lg="6" style="margin-bottom: 16px">
        <el-card shadow="hover" class="flow" @click="begin(f)">
          <div class="name">{{ f.name }}</div>
          <div class="desc">{{ f.remark || '發起「' + f.name + '」' }}</div>
          <div class="ver">v{{ f.version }}</div>
        </el-card>
      </el-col>
    </el-row>

    <el-dialog v-model="open" :title="'發起：' + (cur?.name || '')" width="560px" append-to-body>
      <el-form label-width="90px" @submit.prevent>
        <el-form-item label="標題" required><el-input v-model="form.title" maxlength="100" placeholder="例如：購買伺服器 2 台" /></el-form-item>
        <el-form-item label="業務編號"><el-input v-model="form.businessKey" maxlength="100" placeholder="（選填）對應的單號、訂單編號" /></el-form-item>
        <el-form-item label="表單資料"><DataEditor v-model="rows" /></el-form-item>
      </el-form>
      <template #footer><el-button @click="open = false">取消</el-button><el-button type="primary" :loading="busy" @click="submit">送出</el-button></template>
    </el-dialog>
    <InstanceDetail ref="detail" />
  </div>
</template>

<script setup name="WfStart">
import { ref, reactive, getCurrentInstance } from 'vue'
import DataEditor from '../components/DataEditor.vue'
import InstanceDetail from '../components/InstanceDetail.vue'
import { fromRows } from '../components/wfText'
import { startable, startInstance } from '@/api/workflow'

const { proxy } = getCurrentInstance()
const flows = ref([]); const loading = ref(true); const open = ref(false); const busy = ref(false); const cur = ref(null)
const form = reactive({ title: '', businessKey: '' }); const rows = ref([]); const detail = ref(null)

startable().then(r => { flows.value = r.data }).finally(() => loading.value = false)
function begin(f) { cur.value = f; form.title = ''; form.businessKey = ''; rows.value = []; open.value = true }
async function submit() {
  if (!form.title.trim()) return proxy.$modal.msgWarning('請填標題')
  busy.value = true
  try {
    const r = await startInstance({ definitionCode: cur.value.code, title: form.title, businessKey: form.businessKey || null, data: fromRows(rows.value) })
    open.value = false
    proxy.$modal.msgSuccess('已送出')
    detail.value.show(r.data.instanceId)
  } finally { busy.value = false }
}
</script>

<style scoped>
.flow { cursor: pointer; min-height: 120px }
.name { font-size: 16px; font-weight: bold; margin-bottom: 8px }
.desc { color: #909399; font-size: 13px; min-height: 36px }
.ver { color: #c0c4cc; font-size: 12px; text-align: right }
</style>
