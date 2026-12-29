<template>
  <div class="app-container">
    <el-card class="box-card" v-loading="loading">
      <template #header>
        <div class="header">
          <span class="title">
            <el-icon><Monitor /></el-icon>
            整體狀態
            <el-tag v-if="failed" type="danger" effect="dark" size="large">無法取得</el-tag>
            <el-tag v-else-if="report" :type="statusType(report.status)" effect="dark" size="large">{{ statusText(report.status) }}</el-tag>
          </span>
          <span class="actions">
            <el-switch v-model="auto" active-text="每 10 秒自動更新" />
            <el-button type="primary" plain icon="Refresh" :loading="loading" @click="load">立即檢查</el-button>
          </span>
        </div>
      </template>

      <el-alert v-if="failed" type="error" :closable="false" show-icon
        :title="report ? '無法取得最新狀態，後端可能已停止或網路中斷；以下是 ' + report.checkedAt + ' 的舊資料，僅供參考' : '無法取得健康狀態，後端可能已停止或網路中斷'" />

      <template v-if="report">
        <el-descriptions :column="2" border :class="{ stale: failed }" style="margin-top: 12px">
          <el-descriptions-item label="檢查時間">{{ report.checkedAt }}</el-descriptions-item>
          <el-descriptions-item label="檢查耗時">{{ report.totalDurationMs }} ms</el-descriptions-item>
        </el-descriptions>

        <el-table :data="report.checks" :class="{ stale: failed }" style="margin-top: 16px" row-key="name">
          <el-table-column label="項目" width="160">
            <template #default="{ row }">{{ nameText(row.name) }}</template>
          </el-table-column>
          <el-table-column label="狀態" width="120" align="center">
            <template #default="{ row }">
              <el-tag :type="statusType(row.status)">{{ statusText(row.status) }}</el-tag>
            </template>
          </el-table-column>
          <el-table-column label="說明" prop="description" />
          <el-table-column label="耗時" width="120" align="right">
            <template #default="{ row }">{{ row.durationMs }} ms</template>
          </el-table-column>
        </el-table>

        <p class="tip">
          外部探測（負載平衡器、監控系統）請使用免登入的 <code>GET /health</code>：正常與降級（偏慢）都回 200，任一項異常回 503。
        </p>
      </template>
    </el-card>
  </div>
</template>

<script setup name="HealthStatus">
import { getHealth } from '@/api/monitor/health'

const report = ref(null)
const loading = ref(false)
const failed = ref(false)
const auto = ref(false)
let timer = null

const NAMES = { database: '資料庫', cache: '快取' }
const nameText = (n) => NAMES[n] || n
const statusText = (s) => ({ Healthy: '正常', Degraded: '降級', Unhealthy: '異常' }[s] || s)
const statusType = (s) => ({ Healthy: 'success', Degraded: 'warning', Unhealthy: 'danger' }[s] || 'info')

function load() {
  if (loading.value) return
  loading.value = true
  getHealth().then(res => {
    report.value = res.data
    failed.value = false
  }).catch(() => {
    failed.value = true      // 請求本身失敗（後端掛了），保留上一次的結果供參考
  }).finally(() => {
    loading.value = false
  })
}

watch(auto, (on) => {
  clearInterval(timer)
  timer = on ? setInterval(load, 10000) : null
})
onBeforeUnmount(() => clearInterval(timer))

load()
</script>

<style scoped lang="scss">
.header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  flex-wrap: wrap;
  gap: 8px;
}
.title {
  display: flex;
  align-items: center;
  gap: 8px;
  font-size: 16px;
  font-weight: 600;
}
.actions {
  display: flex;
  align-items: center;
  gap: 16px;
}
.stale {
  opacity: 0.45;   // 過期資料淡化，避免被當成現況
}
.tip {
  margin: 16px 0 0;
  color: var(--el-text-color-secondary);
  font-size: 13px;
}
</style>
