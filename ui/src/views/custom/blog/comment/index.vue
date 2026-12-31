<template>
  <div class="app-container">
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="狀態" prop="status">
        <el-select v-model="queryParams.status" clearable placeholder="全部" style="width: 130px"><el-option label="待審核" value="0" /><el-option label="已顯示" value="1" /></el-select>
      </el-form-item>
      <el-form-item label="關鍵字" prop="keyword"><el-input v-model="queryParams.keyword" clearable style="width: 180px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="success" plain icon="Check" :disabled="multiple" @click="handleApprove()" v-hasPermi="['blog:comment:edit']">通過審核</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['blog:comment:remove']">刪除</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="文章" prop="articleTitle" width="200" :show-overflow-tooltip="true" />
      <el-table-column label="暱稱" prop="nickname" width="120" :show-overflow-tooltip="true" />
      <el-table-column label="留言內容" prop="content" :show-overflow-tooltip="true" />
      <el-table-column label="IP" prop="ip" width="130" />
      <el-table-column label="狀態" align="center" width="90"><template #default="s"><el-tag :type="s.row.status === '1' ? 'success' : 'warning'">{{ s.row.status === '1' ? '已顯示' : '待審核' }}</el-tag></template></el-table-column>
      <el-table-column label="時間" width="170" align="center"><template #default="s">{{ parseTime(s.row.createTime) }}</template></el-table-column>
      <el-table-column label="操作" align="center" width="150">
        <template #default="s">
          <el-button v-if="s.row.status === '0'" link type="primary" @click="handleApprove(s.row)" v-hasPermi="['blog:comment:edit']">通過</el-button>
          <el-button link type="primary" @click="handleDelete(s.row)" v-hasPermi="['blog:comment:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />
  </div>
</template>

<script setup name="BlogComment">
import { listComment, approveComment, delComment } from "@/api/custom/blog"
const { proxy } = getCurrentInstance()
const list = ref([]); const loading = ref(true); const ids = ref([]); const multiple = ref(true); const total = ref(0)
const queryParams = ref({ pageNum: 1, pageSize: 10, status: "0", keyword: undefined })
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
