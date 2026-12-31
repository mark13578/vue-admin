<template>
  <div class="app-container">
    <el-form :model="queryParams" ref="queryRef" :inline="true">
      <el-form-item label="檔名" prop="fileName"><el-input v-model="queryParams.fileName" clearable style="width: 200px" @keyup.enter="handleQuery" /></el-form-item>
      <el-form-item label="類型" prop="type">
        <el-select v-model="queryParams.type" clearable placeholder="全部" style="width: 120px"><el-option label="圖片" value="image" /><el-option label="其他檔案" value="other" /></el-select>
      </el-form-item>
      <el-form-item><el-button type="primary" icon="Search" @click="handleQuery">搜尋</el-button><el-button icon="Refresh" @click="resetQuery">重置</el-button></el-form-item>
    </el-form>
    <el-row :gutter="10" class="mb8">
      <el-col :span="1.5">
        <el-upload :action="uploadAction" :headers="headers" :show-file-list="false" :on-success="onUploaded" :on-error="() => proxy.$modal.msgError('上傳失敗')" v-hasPermi="['blog:file:add']">
          <el-button type="primary" plain icon="Upload">上傳檔案</el-button>
        </el-upload>
      </el-col>
      <el-col :span="1.5"><el-button type="danger" plain icon="Delete" :disabled="multiple" @click="handleDelete()" v-hasPermi="['blog:file:remove']">刪除</el-button></el-col>
      <el-col :span="1.5"><el-button plain icon="Setting" @click="openStorage" v-hasPermi="['blog:file:config']">儲存設定</el-button></el-col>
    </el-row>
    <el-table v-loading="loading" :data="list" @selection-change="handleSelectionChange">
      <el-table-column type="selection" width="55" align="center" />
      <el-table-column label="預覽" width="90" align="center">
        <template #default="s"><el-image v-if="isImage(s.row)" :src="s.row.url" :preview-src-list="[s.row.url]" preview-teleported fit="cover" style="width: 48px; height: 48px" /><span v-else class="ext">{{ s.row.ext }}</span></template>
      </el-table-column>
      <el-table-column label="檔名" prop="fileName" :show-overflow-tooltip="true" />
      <el-table-column label="大小" width="110" align="right"><template #default="s">{{ size(s.row.size) }}</template></el-table-column>
      <el-table-column label="網址（可貼進文章）" :show-overflow-tooltip="true"><template #default="s"><el-link type="primary" :href="s.row.url" target="_blank">{{ s.row.url }}</el-link></template></el-table-column>
      <el-table-column label="上傳時間" width="170" align="center"><template #default="s">{{ parseTime(s.row.createTime) }}</template></el-table-column>
      <el-table-column label="操作" align="center" width="150">
        <template #default="s">
          <el-button link type="primary" @click="copy(s.row.url)">複製網址</el-button>
          <el-button link type="primary" @click="handleDelete(s.row)" v-hasPermi="['blog:file:remove']">刪除</el-button>
        </template>
      </el-table-column>
    </el-table>
    <el-dialog title="檔案儲存設定" v-model="storageOpen" width="600px" append-to-body>
      <el-alert type="info" :closable="false" show-icon class="mb8" title="新上傳的檔案會存到這裡；已經上傳的檔案留在原處。換儲存位置後，舊檔案仍可讀取，但刪除時無法從舊位置刪除。" />
      <el-form :model="sf" label-width="120px">
        <el-form-item label="存放位置">
          <el-radio-group v-model="sf.provider"><el-radio-button value="local">本機</el-radio-button><el-radio-button value="ftp">FTP</el-radio-button><el-radio-button value="r2">Cloudflare R2</el-radio-button></el-radio-group>
        </el-form-item>
        <template v-if="sf.provider !== 'local'">
          <el-form-item label="公開網址前綴"><el-input v-model="sf.publicBaseUrl" placeholder="https://img.example.com（檔案網址 = 前綴 + / + 路徑）" /></el-form-item>
        </template>
        <template v-if="sf.provider === 'ftp'">
          <el-form-item label="主機"><el-input v-model="sf.ftpHost" /></el-form-item>
          <el-form-item label="連接埠"><el-input-number v-model="sf.ftpPort" :min="1" :max="65535" /></el-form-item>
          <el-form-item label="帳號"><el-input v-model="sf.ftpUser" /></el-form-item>
          <el-form-item label="密碼"><el-input v-model="sf.ftpPassword" type="password" show-password placeholder="留空或 ****** = 沿用已儲存的密碼" /></el-form-item>
          <el-form-item label="根資料夾"><el-input v-model="sf.ftpDir" placeholder="/public_html/blog" /></el-form-item>
          <el-form-item label="使用 FTPS"><el-switch v-model="sf.ftpTls" /><span class="hint">建議開啟；關閉時帳號密碼以明文傳送</span></el-form-item>
        </template>
        <template v-if="sf.provider === 'r2'">
          <el-form-item label="帳號 ID"><el-input v-model="sf.r2AccountId" placeholder="Cloudflare Account ID" /></el-form-item>
          <el-form-item label="Access Key ID"><el-input v-model="sf.r2AccessKeyId" /></el-form-item>
          <el-form-item label="Secret"><el-input v-model="sf.r2SecretAccessKey" type="password" show-password placeholder="留空或 ****** = 沿用已儲存的值" /></el-form-item>
          <el-form-item label="Bucket"><el-input v-model="sf.r2Bucket" /></el-form-item>
        </template>
      </el-form>
      <template #footer>
        <el-button v-if="sf.provider !== 'local'" :loading="testing" @click="doTest">測試連線</el-button>
        <el-button type="primary" @click="doSave">儲 存</el-button><el-button @click="storageOpen = false">取 消</el-button>
      </template>
    </el-dialog>
    <pagination v-show="total > 0" :total="total" v-model:page="queryParams.pageNum" v-model:limit="queryParams.pageSize" @pagination="getList" />
  </div>
</template>

<script setup name="BlogFile">
import { listFile, delFile, blogUploadPath, getStorage, saveStorage, testStorage } from "@/api/custom/blog"
import { getToken } from "@/utils/auth"
const { proxy } = getCurrentInstance()
const list = ref([]); const loading = ref(true); const ids = ref([]); const multiple = ref(true); const total = ref(0)
const storageOpen = ref(false); const testing = ref(false); const sf = ref({ provider: "local" })
function openStorage() { getStorage().then(r => { sf.value = r.data; storageOpen.value = true }) }
function doSave() { saveStorage(sf.value).then(() => { proxy.$modal.msgSuccess("已儲存"); storageOpen.value = false }) }
function doTest() { testing.value = true; testStorage(sf.value).then(r => proxy.$modal.msgSuccess(r.msg)).finally(() => testing.value = false) }
const queryParams = ref({ pageNum: 1, pageSize: 10, fileName: undefined, type: undefined })
const uploadAction = import.meta.env.VITE_APP_BASE_API + blogUploadPath
const headers = { Authorization: "Bearer " + getToken() }
const IMG = [".png", ".jpg", ".jpeg", ".gif", ".webp"]
const isImage = (r) => IMG.includes(r.ext)
const size = (n) => n > 1048576 ? (n / 1048576).toFixed(1) + " MB" : Math.max(1, Math.round(n / 1024)) + " KB"
function getList() { loading.value = true; listFile(queryParams.value).then(r => { list.value = r.rows; total.value = r.total }).finally(() => loading.value = false) }
function handleQuery() { queryParams.value.pageNum = 1; getList() }
function resetQuery() { proxy.resetForm("queryRef"); handleQuery() }
function handleSelectionChange(sel) { ids.value = sel.map(i => i.fileId); multiple.value = !sel.length }
function onUploaded(res) { if (res.code === 200) { proxy.$modal.msgSuccess("上傳成功"); getList() } else proxy.$modal.msgError(res.msg || "上傳失敗") }
function copy(url) { navigator.clipboard?.writeText(location.origin + url).then(() => proxy.$modal.msgSuccess("已複製")) }
function handleDelete(row) {
  const target = row?.fileId || ids.value
  proxy.$modal.confirm("刪除後，已經貼進文章的這些檔案會失效，是否確認刪除？").then(() => delFile(target)).then(() => { getList(); proxy.$modal.msgSuccess("刪除成功") }).catch(() => {})
}
getList()
</script>

<style scoped>
.ext { color: #909399; font-size: 12px; }
.hint { margin-left: 10px; color: #909399; font-size: 12px; }
</style>
