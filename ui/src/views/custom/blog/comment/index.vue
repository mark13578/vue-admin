<template>
  <div class="app-container">
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="來源" prop="scope">
        <el-select v-model="queryParams.scope" clearable placeholder="全部" style="width: 130px"><el-option label="文章留言" value="article" /><el-option label="留言板" value="board" /></el-select>
      </el-form-item>
      <el-form-item label="狀態" prop="status">
        <el-select v-model="queryParams.status" clearable placeholder="全部" style="width: 130px"><el-option label="待審核" value="0" /><el-option label="已顯示" value="1" /></el-select>
      </el-form-item>
      <el-form-item label="關鍵字" prop="keyword"><el-input v-model="queryParams.keyword" clearable style="width: 180px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="success" plain icon="Check" :disabled="multiple" @click="handleApprove()" v-hasPermi="['blog:comment:edit']">通過審核</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['blog:comment:remove']">刪除</el-button></el-col>
      <el-col :span="1.5"><el-button plain icon="Lock" @click="openBlocks">黑名單</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="文章" prop="articleTitle" width="200" :show-overflow-tooltip="true" />
      <el-table-column label="暱稱" prop="nickname" width="120" :show-overflow-tooltip="true" />
      <el-table-column label="留言內容" :show-overflow-tooltip="true"><template #default="s"><el-tag v-if="s.row.isAuthor" size="small" class="mr4">站長</el-tag><el-tag v-if="s.row.parentId" size="small" type="info" class="mr4">回覆</el-tag>{{ s.row.content }}</template></el-table-column>
      <el-table-column label="讚" prop="likeNum" align="center" width="60" />
      <el-table-column label="IP" width="140"><template #default="s"><el-tooltip :content="s.row.userAgent || '（無瀏覽器資訊）'" placement="top"><span>{{ s.row.ip || '-' }}</span></el-tooltip></template></el-table-column>
      <el-table-column label="狀態" align="center" width="90"><template #default="s"><el-tag :type="s.row.status === '1' ? 'success' : 'warning'">{{ s.row.status === '1' ? '已顯示' : '待審核' }}</el-tag></template></el-table-column>
      <el-table-column label="時間" width="170" align="center"><template #default="s">{{ parseTime(s.row.createTime) }}</template></el-table-column>
      <el-table-column label="操作" align="center" width="260">
        <template #default="s">
          <el-button link type="primary" @click="openReply(s.row)" v-hasPermi="['blog:comment:edit']">回覆</el-button>
          <el-button v-if="s.row.ip && !s.row.isAuthor" link type="warning" @click="blockIp(s.row)" v-hasPermi="['blog:comment:edit']">封鎖IP</el-button>
          <el-button v-if="s.row.status === '0'" link type="primary" @click="handleApprove(s.row)" v-hasPermi="['blog:comment:edit']">通過</el-button>
          <el-button link type="primary" @click="handleDelete(s.row)" v-hasPermi="['blog:comment:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />
    <el-dialog title="留言黑名單" v-model="blockOpen" width="640px" append-to-body>
      <el-form :inline="true" @submit.prevent>
        <el-form-item><el-select v-model="blockForm.kind" style="width: 100px"><el-option label="IP" value="ip" /><el-option label="暱稱" value="nickname" /></el-select></el-form-item>
        <el-form-item><el-input v-model="blockForm.value" placeholder="IP 或暱稱" style="width: 180px" /></el-form-item>
        <el-form-item><el-input v-model="blockForm.reason" placeholder="原因（選填）" style="width: 160px" /></el-form-item>
        <el-form-item><el-button type="primary" @click="submitBlock">加入</el-button></el-form-item>
      </el-form>
      <el-table :data="blocks" size="small">
        <el-table-column label="類型" width="80"><template #default="s">{{ s.row.kind === 'ip' ? 'IP' : '暱稱' }}</template></el-table-column>
        <el-table-column label="內容" prop="value" />
        <el-table-column label="原因" prop="reason" :show-overflow-tooltip="true" />
        <el-table-column label="" width="70"><template #default="s"><el-button link type="danger" @click="removeBlock(s.row)">移除</el-button></template></el-table-column>
      </el-table>
    </el-dialog>
    <el-dialog title="站長回覆" v-model="replyOpen" width="480px" append-to-body>
      <div class="quote">{{ replyTarget?.nickname }}：{{ replyTarget?.content }}</div>
      <el-input v-model="replyText" type="textarea" :rows="4" maxlength="1000" show-word-limit placeholder="回覆內容（送出後直接顯示在前台，並標示為站長）" />
      <template #footer><el-button type="primary" @click="submitReply">送 出</el-button><el-button @click="replyOpen = false">取 消</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="BlogComment">
import { listComment, approveComment, delComment, replyComment, listBlock, addBlock, delBlock } from "@/api/custom/blog"
const { proxy } = getCurrentInstance()
const list = ref([]); const loading = ref(true); const ids = ref([]); const multiple = ref(true); const total = ref(0)
const queryParams = ref({ pageNum: 1, pageSize: 10, status: "0", keyword: undefined, scope: undefined })
const blockOpen = ref(false); const blocks = ref([]); const blockForm = ref({ kind: "ip", value: "", reason: "" })
function loadBlocks() { listBlock({ pageNum: 1, pageSize: 100 }).then(r => blocks.value = r.rows) }
function openBlocks() { loadBlocks(); blockOpen.value = true }
function submitBlock() { addBlock(blockForm.value).then(() => { blockForm.value.value = ""; blockForm.value.reason = ""; loadBlocks(); proxy.$modal.msgSuccess("已加入") }) }
function removeBlock(row) { delBlock(row.blockId).then(() => { loadBlocks(); proxy.$modal.msgSuccess("已移除") }) }
function blockIp(row) {
  proxy.$modal.confirm("封鎖 " + row.ip + "？此 IP 之後無法在前台留言（已有的留言不受影響）。").then(() => addBlock({ kind: "ip", value: row.ip, reason: "留言：" + row.content.slice(0, 40) })).then(() => proxy.$modal.msgSuccess("已封鎖")).catch(() => {})
}
const replyOpen = ref(false); const replyTarget = ref(null); const replyText = ref("")
function openReply(row) { replyTarget.value = row; replyText.value = ""; replyOpen.value = true }
function submitReply() {
  if (!replyText.value.trim()) return proxy.$modal.msgError("請輸入回覆內容")
  replyComment({ parentId: replyTarget.value.commentId, content: replyText.value }).then(() => { proxy.$modal.msgSuccess("已回覆"); replyOpen.value = false; getList() })
}
function getList() { loading.value = true; listComment(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); queryParams.value.status = "0"; handleQuery() }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.commentId); multiple.value = !sel.length }
function handleApprove(row) { approveComment(row?.commentId || ids.value).then(() => { proxy.$modal.msgSuccess("已通過"); getList() }) }
function handleDelete(row) {
  const target = row?.commentId || ids.value
  proxy.$modal.confirm("是否確認刪除選取的留言？").then(() => delComment(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
getList()
</script>

<style scoped>
.mr4 { margin-right: 4px; }
.quote { background: #f5f7fa; border-left: 3px solid #dcdfe6; padding: 8px 12px; margin-bottom: 10px; color: #606266; }
</style>
