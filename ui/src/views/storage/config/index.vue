<template>
  <div class="app-container">
    <el-alert type="info" :closable="false" show-icon style="margin-bottom: 14px" title="業務附件（例如自訂表單的附件欄位）存放位置。檔案不公開，下載一定要登入並符合單據權限。每個租戶各自一份設定。" />
    <el-form :model="form" label-width="130px" style="max-width: 720px" v-loading="loading">
      <el-form-item label="存放位置">
        <el-radio-group v-model="form.provider">
          <el-radio-button label="local">本機／網路路徑</el-radio-button><el-radio-button label="ftp">FTP</el-radio-button><el-radio-button label="r2">Cloudflare R2</el-radio-button>
        </el-radio-group>
      </el-form-item>
      <el-form-item label="單檔大小上限"><el-input-number v-model="form.maxSizeMb" :min="1" :max="500" controls-position="right" /> MB</el-form-item>

      <template v-if="form.provider === 'local'">
        <el-form-item label="資料夾">
          <el-input v-model="form.localDir" placeholder="留空 = 網站目錄下的 uploads；也可填網路路徑，例如 \\fileserver\markke" />
          <div class="hint">網路路徑（File Server）要確定執行網站的帳號有讀寫權限。若網站以 Windows 服務執行，請把服務的「登入身分」設成有權限的網域帳號，不能用預設的本機系統帳號。</div>
        </el-form-item>
      </template>
      <template v-else-if="form.provider === 'ftp'">
        <el-form-item label="主機"><el-input v-model="form.ftpHost" /></el-form-item>
        <el-form-item label="連接埠"><el-input-number v-model="form.ftpPort" :min="1" :max="65535" controls-position="right" /></el-form-item>
        <el-form-item label="帳號"><el-input v-model="form.ftpUser" /></el-form-item>
        <el-form-item label="密碼"><el-input v-model="form.ftpPassword" type="password" show-password placeholder="留空或維持 ****** 表示不修改" /></el-form-item>
        <el-form-item label="根資料夾"><el-input v-model="form.ftpDir" placeholder="/markke" /></el-form-item>
        <el-form-item label="使用 FTPS"><el-switch v-model="form.ftpTls" /></el-form-item>
      </template>
      <template v-else>
        <el-form-item label="帳號 ID"><el-input v-model="form.r2AccountId" /></el-form-item>
        <el-form-item label="Access Key ID"><el-input v-model="form.r2AccessKeyId" /></el-form-item>
        <el-form-item label="Secret"><el-input v-model="form.r2SecretAccessKey" type="password" show-password placeholder="留空或維持 ****** 表示不修改" /></el-form-item>
        <el-form-item label="Bucket"><el-input v-model="form.r2Bucket" /></el-form-item>
      </template>

      <el-form-item>
        <el-button type="primary" :loading="busy" v-hasPermi="['storage:config:edit']" @click="save">儲存</el-button>
        <el-button :loading="testing" v-hasPermi="['storage:config:edit']" @click="test">測試連線（寫入、讀回、刪除）</el-button>
      </el-form-item>
      <div class="hint" style="margin-left: 130px">換儲存位置後，舊的檔案仍在原位置：要下載舊檔，得暫時改回原設定。建議長期使用的系統一開始就決定好位置。</div>
    </el-form>
  </div>
</template>

<script setup name="StorageConfig">
import { ref, reactive, getCurrentInstance } from 'vue'
import { getStorageConfig, saveStorageConfig, testStorage } from '@/api/dynamic'

const { proxy } = getCurrentInstance()
const form = reactive({ provider: 'local', maxSizeMb: 50, localDir: '', ftpPort: 21, ftpDir: '/', ftpTls: true })
const loading = ref(false); const busy = ref(false); const testing = ref(false)

getStorageConfig().then(r => Object.assign(form, r.data)).finally(() => loading.value = false)
async function save() { busy.value = true; try { await saveStorageConfig({ ...form }); proxy.$modal.msgSuccess('已儲存') } finally { busy.value = false } }
async function test() { testing.value = true; try { const r = await testStorage({ ...form }); proxy.$modal.msgSuccess(r.msg || '測試成功') } finally { testing.value = false } }
</script>

<style scoped>
.hint { color: #909399; font-size: 12px; line-height: 1.5 }
</style>
