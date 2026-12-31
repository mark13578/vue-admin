<template>
  <div class="app-container">
    <el-card shadow="never" class="mb8">
      <template #header><b>LINE／微信綁定</b></template>
      <div v-for="b in bindings" :key="b.channelType" class="bind-row">
        <span class="name">{{ b.name }}</span>
        <el-tag v-if="b.bound" type="success">已綁定</el-tag>
        <el-tag v-else type="info">未綁定</el-tag>
        <span v-if="!b.channelEnabled" class="hint">（管理員尚未啟用此通道）</span>
        <template v-else>
          <el-button v-if="!b.bound" type="primary" size="small" @click="makeCode(b)">取得綁定碼</el-button>
          <el-button v-else size="small" @click="doUnbind(b)">解除綁定</el-button>
        </template>
        <span v-if="codes[b.channelType]" class="code">
          請在 {{ codes[b.channelType].minutes }} 分鐘內，把這組數字傳給公司的{{ b.name }}官方帳號：<b>{{ codes[b.channelType].code }}</b>
        </span>
      </div>
    </el-card>

    <el-card shadow="never">
      <template #header>
        <div style="display:flex;justify-content:space-between;align-items:center">
          <b>站內信</b>
          <span><el-button size="small" @click="markAll">全部標為已讀</el-button></span>
        </div>
      </template>
      <el-table v-loading="loading" :data="list">
        <el-table-column label="" width="40" align="center"><template #default="s"><span v-if="!s.row.isRead" class="dot" /></template></el-table-column>
        <el-table-column label="標題" prop="title" width="220" :show-overflow-tooltip="true" />
        <el-table-column label="內容" prop="content" :show-overflow-tooltip="true" />
        <el-table-column label="時間" width="170" align="center"><template #default="s">{{ parseTime(s.row.createTime) }}</template></el-table-column>
        <el-table-column label="操作" width="170" align="center">
          <template #default="s">
            <el-button v-if="s.row.link" link type="primary" @click="openLink(s.row)">前往</el-button>
            <el-button v-if="!s.row.isRead" link type="primary" @click="markRead(s.row)">已讀</el-button>
            <el-button link type="danger" @click="remove(s.row)">刪除</el-button>
          </template>
        </el-table-column>
      </el-table>
      <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />
    </el-card>
  </div>
</template>

<script setup name="NotifyMy">
import { listInbox, readInbox, readAllInbox, delInbox, myBindings, createBindCode, unbind } from "@/api/notify"
const { proxy } = getCurrentInstance()
const router = useRouter()
const list = ref([]); const loading = ref(true); const total = ref(0)
const queryParams = ref({ pageNum: 1, pageSize: 10 })
const bindings = ref([]); const codes = reactive({})

function getList() { loading.value = true; listInbox(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function loadBindings() { myBindings().then(r => bindings.value = r.data) }
function makeCode(b) { createBindCode(b.channelType).then(r => { codes[b.channelType] = { code: r.code2, minutes: r.minutes } }) }
function doUnbind(b) { proxy.$modal.confirm("解除綁定後，就收不到" + b.name + "通知，確定嗎？").then(() => unbind(b.channelType)).then(() => { delete codes[b.channelType]; loadBindings() }).catch(() => {}) }
function markRead(row) { readInbox(row.msgId).then(getList) }
function markAll() { readAllInbox().then(getList) }
function remove(row) { delInbox(row.msgId).then(getList) }
function openLink(row) {
  if (!row.isRead) readInbox(row.msgId)
  if (/^https?:/i.test(row.link)) window.open(row.link, "_blank")
  else router.push(row.link)
}
loadBindings()
getList()
</script>

<style scoped>
.bind-row { display: flex; align-items: center; gap: 12px; padding: 8px 0; flex-wrap: wrap; }
.name { width: 90px; font-weight: 600; }
.hint { color: #909399; font-size: 12px; }
.code { color: #606266; }
.code b { font-size: 20px; letter-spacing: 3px; color: #409eff; }
.dot { display: inline-block; width: 8px; height: 8px; border-radius: 50%; background: #f56c6c; }
</style>
