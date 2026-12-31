<template>
  <div class="app-container">
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="通道" prop="channelType">
        <el-select v-model="queryParams.channelType" clearable placeholder="全部" style="width: 140px"><el-option v-for="(n, k) in channelNames" :key="k" :label="n" :value="k" /></el-select>
      </el-form-item>
      <el-form-item label="結果" prop="status">
        <el-select v-model="queryParams.status" clearable placeholder="全部" style="width: 120px"><el-option label="成功" value="success" /><el-option label="失敗" value="failed" /><el-option label="略過" value="skipped" /></el-select>
      </el-form-item>
      <el-form-item label="收件人" prop="recipient"><el-input v-model="queryParams.recipient" clearable style="width: 160px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" @click="handleClean" v-hasPermi="['notify:log:remove']">清空</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list">
      <el-table-column label="時間" width="170" align="center"><template #default="s">{{ parseTime(s.row.createTime) }}</template></el-table-column>
      <el-table-column label="通道" width="110" align="center"><template #default="s">{{ channelNames[s.row.channelType] || s.row.channelType }}</template></el-table-column>
      <el-table-column label="收件人" prop="recipient" :show-overflow-tooltip="true" width="220" />
      <el-table-column label="事件" prop="eventCode" width="160" :show-overflow-tooltip="true" />
      <el-table-column label="標題" prop="title" :show-overflow-tooltip="true" />
      <el-table-column label="結果" width="90" align="center">
        <template #default="s"><el-tag :type="{ success: 'success', failed: 'danger', skipped: 'info' }[s.row.status]">{{ { success: '成功', failed: '失敗', skipped: '略過' }[s.row.status] }}</el-tag></template>
      </el-table-column>
      <el-table-column label="原因" prop="error" :show-overflow-tooltip="true" />
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />
  </div>
</template>

<script setup name="NotifyLog">
import { listNotifyLog, cleanNotifyLog } from "@/api/notify"
const { proxy } = getCurrentInstance()
const channelNames = { email: "Email", line: "LINE", wechat: "微信公眾號", inapp: "站內信" }
const list = ref([]); const loading = ref(true); const total = ref(0)
const queryParams = ref({ pageNum: 1, pageSize: 10, channelType: undefined, status: undefined, recipient: undefined })
function getList() { loading.value = true; listNotifyLog(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); handleQuery() }
function handleClean() { proxy.$modal.confirm("是否確認清空所有發送紀錄？").then(() => cleanNotifyLog()).then(() => { getList(); proxy.$modal.msgSuccess("已清空") }).catch(() => {}) }
getList()
</script>
