<template>
  <div class="app-container">
    <el-form :inline="true" @submit.prevent>
      <el-form-item label="起單期間"><el-date-picker v-model="range" type="daterange" start-placeholder="開始" end-placeholder="結束" style="width: 260px" /></el-form-item>
      <el-form-item label="流程"><el-select v-model="code" clearable placeholder="全部" style="width: 200px"><el-option v-for="w in flows" :key="w.code" :label="w.name" :value="w.code" /></el-select></el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="load">查詢</el-button></el-form-item>
    </el-form>
    <div v-loading="loading">
      <el-alert type="info" :closable="false" show-icon style="margin-bottom: 12px" :title="`期間內共 ${r.total || 0} 張單據。時數為實際經過的小時（不扣假日）；逾時率 = 超過期限才處理（或仍未處理）的待辦占有設定期限待辦的比例。`" />
      <el-divider content-position="left">各流程</el-divider>
      <el-table :data="r.byFlow" size="small">
        <el-table-column label="流程" prop="name" min-width="160" /><el-table-column label="件數" prop="total" width="80" />
        <el-table-column label="核准" prop="approved" width="80" /><el-table-column label="否決" prop="rejected" width="80" /><el-table-column label="進行中" prop="running" width="90" /><el-table-column label="撤回" prop="withdrawn" width="80" />
        <el-table-column label="平均核准時數" prop="avgHours" width="130" />
      </el-table>
      <el-divider content-position="left">各關卡（平均處理時數由長到短，越上面越是瓶頸）</el-divider>
      <el-table :data="r.byNode" size="small">
        <el-table-column label="流程" prop="flow" min-width="140" /><el-table-column label="關卡" prop="node" min-width="120" />
        <el-table-column label="待辦數" prop="tasks" width="90" /><el-table-column label="未處理" prop="pending" width="90" />
        <el-table-column label="平均處理時數" prop="avgHours" width="130" />
        <el-table-column label="逾時率" width="100"><template #default="{ row }">{{ row.overdueRate == null ? '—' : row.overdueRate + '%' }}</template></el-table-column>
      </el-table>
      <el-row :gutter="16">
        <el-col :span="14"><el-divider content-position="left">卡最久的待辦（前 10）</el-divider>
          <el-table :data="r.stuck" size="small"><el-table-column label="單號" min-width="100"><template #default="{ row }">{{ row.docNo || row.instanceId }}</template></el-table-column><el-table-column label="標題" prop="title" min-width="150" show-overflow-tooltip /><el-table-column label="關卡" prop="node" width="110" /><el-table-column label="簽核人" prop="assignee" width="90" /><el-table-column label="已等(時)" prop="waitingHours" width="90" /></el-table></el-col>
        <el-col :span="10"><el-divider content-position="left">處理人（前 10）</el-divider>
          <el-table :data="r.byUser" size="small"><el-table-column label="人員" prop="user" /><el-table-column label="已處理" prop="count" width="90" /><el-table-column label="平均時數" prop="avgHours" width="90" /></el-table></el-col>
      </el-row>
    </div>
  </div>
</template>

<script setup name="WfReport">
import { ref } from 'vue'
import { wfReport, startable } from '@/api/workflow'

const range = ref([new Date(Date.now() - 30 * 86400000), new Date()]); const code = ref(''); const flows = ref([]); const r = ref({}); const loading = ref(false)
function load() {
  loading.value = true
  const end = range.value?.[1] ? new Date(range.value[1].getTime() + 86400000) : undefined
  wfReport({ from: range.value?.[0]?.toISOString(), to: end?.toISOString(), code: code.value || undefined }).then(x => { r.value = x.data }).finally(() => loading.value = false)
}
startable().then(x => { flows.value = x.data })
load()
</script>
