<template>
  <div class="app-container">
    <el-alert type="info" :closable="false" show-icon class="mb8">
      <template #title>
        前台公開網址：<el-link type="primary" :href="publicUrl" target="_blank">{{ publicUrl }}</el-link>（免登入，已發布的文章才會顯示）
      </template>
    </el-alert>
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="標題" prop="title"><el-input v-model="queryParams.title" clearable style="width: 200px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item label="分類" prop="categoryId">
        <el-select v-model="queryParams.categoryId" clearable placeholder="全部" style="width: 160px"><el-option v-for="c in categories" :key="c.categoryId" :label="c.categoryName" :value="c.categoryId" /></el-select>
      </el-form-item>
      <el-form-item label="狀態" prop="status">
        <el-select v-model="queryParams.status" clearable placeholder="全部" style="width: 120px"><el-option label="草稿" value="0" /><el-option label="已發布" value="1" /></el-select>
      </el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5"><el-button type="primary" plain icon="Plus" @click="handleAdd" v-hasPermi="['blog:article:add']">新增</el-button></el-col>
      <el-col :span="1.5"><el-button type="success" plain icon="Edit" :disabled="single" @click="handleUpdate()" v-hasPermi="['blog:article:edit']">修改</el-button></el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['blog:article:remove']">刪除</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="標題" :show-overflow-tooltip="true">
        <template #default="s"><el-tag v-if="s.row.pinned" type="danger" size="small" class="mr4">置頂</el-tag>{{ s.row.title }}</template>
      </el-table-column>
      <el-table-column label="分類" width="120"><template #default="s">{{ categoryName(s.row.categoryId) }}</template></el-table-column>
      <el-table-column label="狀態" align="center" width="90"><template #default="s"><el-tag :type="s.row.status === '1' ? 'success' : 'info'">{{ s.row.status === '1' ? '已發布' : '草稿' }}</el-tag></template></el-table-column>
      <el-table-column label="瀏覽" prop="views" align="center" width="80" />
      <el-table-column label="發布時間" width="170" align="center"><template #default="s">{{ s.row.publishTime ? parseTime(s.row.publishTime) : '-' }}</template></el-table-column>
      <el-table-column label="操作" align="center" width="200">
        <template #default="s">
          <el-link v-if="s.row.status === '1'" type="primary" :href="publicUrl + '/post/' + s.row.articleId" target="_blank" class="mr4">查看</el-link>
          <el-button link type="primary" icon="Edit" @click="handleUpdate(s.row)" v-hasPermi="['blog:article:edit']">修改</el-button>
          <el-button link type="primary" icon="Delete" @click="handleDelete(s.row)" v-hasPermi="['blog:article:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />

    <el-dialog :title="title" v-model="open" width="1000px" top="4vh" append-to-body>
      <el-form ref="formRef" :model="form" :rules="rules" label-width="80px">
        <el-row :gutter="16">
          <el-col :span="16"><el-form-item label="標題" prop="title"><el-input v-model="form.title" maxlength="200" /></el-form-item></el-col>
          <el-col :span="8">
            <el-form-item label="分類"><el-select v-model="form.categoryId" clearable placeholder="未分類" style="width: 100%"><el-option v-for="c in categories" :key="c.categoryId" :label="c.categoryName" :value="c.categoryId" /></el-select></el-form-item>
          </el-col>
        </el-row>
        <el-form-item label="標籤">
          <el-select v-model="form.tagNames" multiple filterable allow-create default-first-option placeholder="選擇或直接輸入新標籤" style="width: 100%"><el-option v-for="t in tagList" :key="t" :label="t" :value="t" /></el-select>
        </el-form-item>
        <el-form-item label="摘要"><el-input v-model="form.summary" type="textarea" :rows="2" maxlength="500" placeholder="留空則自動取內文開頭" /></el-form-item>
        <el-form-item label="封面">
          <el-input v-model="form.cover" placeholder="貼上網址，或按右邊上傳圖片（選填）" style="width: calc(100% - 100px)" />
          <el-upload :action="uploadAction" :headers="headers" :show-file-list="false" accept=".png,.jpg,.jpeg,.gif,.webp" :on-success="onCoverUploaded" style="margin-left: 8px"><el-button>上傳圖片</el-button></el-upload>
        </el-form-item>
        <el-form-item label="編輯器">
          <el-radio-group v-model="form.contentType" @change="onTypeChange">
            <el-radio-button value="md">Markdown</el-radio-button><el-radio-button value="html">富文本（所見即所得）</el-radio-button>
          </el-radio-group>
          <span class="hint">切換編輯器不會轉換內容，請在寫內容之前先決定。</span>
        </el-form-item>
        <el-form-item label="內容" prop="content">
          <div style="width: 100%">
            <template v-if="form.contentType === 'html'">
              <Editor v-if="open" v-model="form.content" :min-height="320" :action="uploadPath" :image-url="(res) => res.data.url" />
            </template>
            <template v-else>
              <el-radio-group v-model="mode" size="small" style="margin-bottom: 6px" @change="onMode">
                <el-radio-button value="edit">編輯</el-radio-button><el-radio-button value="preview">預覽</el-radio-button>
              </el-radio-group>
              <el-input v-show="mode === 'edit'" v-model="form.content" type="textarea" :rows="16" placeholder="用 Markdown 撰寫：# 標題、**粗體**、[連結](https://…)、![圖片](網址)、``` 程式碼 ```" />
              <div v-show="mode === 'preview'" class="preview" v-html="previewHtml" />
            </template>
          </div>
        </el-form-item>
        <el-form-item label="附件">
          <div style="width: 100%">
            <div v-for="(f, i) in form.attachments" :key="i" class="att"><el-link :href="f.url" target="_blank">{{ f.name }}</el-link><el-button link type="danger" @click="form.attachments.splice(i, 1)">移除</el-button></div>
            <el-upload :action="uploadAction" :headers="headers" :show-file-list="false" :on-success="onAttachUploaded" :disabled="form.attachments.length >= 10"><el-button icon="Paperclip">上傳附件（最多 10 個）</el-button></el-upload>
          </div>
        </el-form-item>
        <el-row>
          <el-col :span="8"><el-form-item label="狀態"><el-radio-group v-model="form.status"><el-radio value="0">草稿</el-radio><el-radio value="1">發布</el-radio></el-radio-group></el-form-item></el-col>
          <el-col :span="8"><el-form-item label="置頂"><el-switch v-model="form.pinned" /></el-form-item></el-col>
          <el-col :span="8"><el-form-item label="開放留言"><el-switch v-model="form.allowComment" /></el-form-item></el-col>
        </el-row>
      </el-form>
      <template #footer><el-button type="primary" @click="submitForm">確 定</el-button><el-button @click="open = false">取 消</el-button></template>
    </el-dialog>
  </div>
</template>

<script setup name="BlogArticle">
import { listArticle, getArticle, addArticle, updateArticle, delArticle, previewArticle, categoryOptions, tagOptions, blogInfo, blogUploadPath } from "@/api/custom/blog"
import Editor from "@/components/Editor"
import { getToken } from "@/utils/auth"
const { proxy } = getCurrentInstance()
const list = ref([]); const open = ref(false); const loading = ref(true); const ids = ref([])
const single = ref(true); const multiple = ref(true); const total = ref(0); const title = ref("")
const categories = ref([]); const tagList = ref([]); const mode = ref("edit"); const previewHtml = ref("")
const uploadPath = blogUploadPath
const uploadAction = import.meta.env.VITE_APP_BASE_API + blogUploadPath
const headers = { Authorization: "Bearer " + getToken() }
const publicUrl = ref(location.origin + "/blog/default")
const data = reactive({
  form: {},
  queryParams: { pageNum: 1, pageSize: 10, title: undefined, categoryId: undefined, status: undefined },
  rules: { title: [{ required: true, message: "標題不能為空", trigger: "blur" }], content: [{ required: true, message: "內容不能為空", trigger: "blur" }] }
})
const { queryParams, form, rules } = toRefs(data)
const categoryName = (id) => categories.value.find(c => c.categoryId === id)?.categoryName || "-"

function getList() { loading.value = true; listArticle(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); handleQuery() }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.articleId); single.value = sel.length != 1; multiple.value = !sel.length }
function reset() { form.value = { articleId: undefined, title: "", summary: "", content: "", cover: "", categoryId: undefined, status: "0", pinned: false, allowComment: true, tagNames: [], contentType: "md", attachments: [] }; mode.value = "edit"; proxy.resetForm("formRef") }
function loadOptions() { categoryOptions().then(r => categories.value = r.data); tagOptions().then(r => tagList.value = r.data) }
function onMode(v) { if (v === "preview") previewArticle(form.value.content, "md").then(r => previewHtml.value = r.data) }
function onTypeChange() { if (!form.value.articleId) form.value.content = "" }
function onCoverUploaded(res) { if (res.code === 200) form.value.cover = res.data.url; else proxy.$modal.msgError(res.msg || "上傳失敗") }
function onAttachUploaded(res) { if (res.code === 200) form.value.attachments.push({ name: res.data.fileName, url: res.data.url }); else proxy.$modal.msgError(res.msg || "上傳失敗") }
function handleAdd() { reset(); loadOptions(); open.value = true; title.value = "新增文章" }
function handleUpdate(row) {
  reset(); loadOptions()
  getArticle(row?.articleId || ids.value[0]).then(r => { form.value = { ...r.data, attachments: r.data.attachments || [] }; open.value = true; title.value = "修改文章" })
}
function submitForm() {
  proxy.$refs["formRef"].validate(valid => {
    if (!valid) return
    const req = form.value.articleId != undefined ? updateArticle : addArticle
    req(form.value).then(() => { proxy.$modal.msgSuccess("儲存成功"); open.value = false; getList() })
  })
}
function handleDelete(row) {
  const target = row?.articleId || ids.value
  proxy.$modal.confirm("刪除文章也會一併刪除它的留言，是否確認刪除？").then(() => delArticle(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
categoryOptions().then(r => categories.value = r.data)
blogInfo().then(r => { publicUrl.value = location.origin + r.data.publicPath })
getList()
</script>

<style scoped>
.mr4 { margin-right: 4px; }
.hint { margin-left: 10px; color: #909399; font-size: 12px; }
.att { display: flex; justify-content: space-between; max-width: 480px; margin-bottom: 4px; }
.preview { border: 1px solid #dcdfe6; border-radius: 4px; padding: 8px 16px; min-height: 320px; max-height: 420px; overflow: auto; }
.preview :deep(img) { max-width: 100%; }
.preview :deep(pre) { background: #f5f7fa; padding: 10px; overflow: auto; }
</style>
