<template>
  <div class="app-container">
    <el-alert type="info" :closable="false" show-icon class="mb8"
      title="每個租戶各自設定自己的通道金鑰。啟用後，通知規則與程式碼發出的通知才會經過該通道；使用者要先到「我的通知」綁定，才收得到 LINE／微信通知。" />
    <el-row :gutter="16">
      <el-col v-for="ch in channels" :key="ch.channelType" :xs="24" :md="12" class="mb8">
        <el-card shadow="never">
          <template #header>
            <div style="display:flex;align-items:center;justify-content:space-between">
              <b>{{ ch.name }}</b>
              <el-switch v-model="ch.enabled" active-text="啟用" inactive-text="停用" :disabled="!hasEdit" @change="save(ch)" />
            </div>
          </template>
          <el-form label-width="150px" v-if="ch.fields.length">
            <el-form-item v-for="f in ch.fields" :key="f.key" :label="labels[f.key] || f.key">
              <el-switch v-if="f.key === 'enableSsl'" :model-value="ch.config[f.key] === 'true'" @update:model-value="v => ch.config[f.key] = String(v)" />
              <el-input v-else v-model="ch.config[f.key]" :type="f.secret ? 'password' : 'text'" show-password :placeholder="hints[f.key] || ''" clearable>
              </el-input>
            </el-form-item>
            <el-form-item v-if="ch.webhook" label="回呼網址">
              <el-input :model-value="webhookUrl(ch)" readonly>
                <template #append><el-button icon="CopyDocument" @click="copy(webhookUrl(ch))" /></template>
              </el-input>
              <div class="hint">{{ ch.channelType === 'line' ? '填到 LINE Developers 的 Webhook URL，並開啟「Use webhook」。' : '填到公眾號後台「基本配置」的伺服器地址（URL），訊息加解密請選「明文模式」。' }}若前端與後端網址不同，請改用後端對外網址。</div>
            </el-form-item>
          </el-form>
          <div v-else class="hint">站內信不需要設定。啟用後，通知會出現在使用者的「我的通知」。</div>
          <div style="margin-top:12px" v-hasPermi="['notify:channel:edit']">
            <el-button type="primary" @click="save(ch)">儲存</el-button>
            <el-button @click="test(ch)">發送測試給我</el-button>
          </div>
        </el-card>
      </el-col>
    </el-row>
  </div>
</template>

<script setup name="NotifyChannel">
import { listChannel, saveChannel, testChannel } from "@/api/notify"
import useUserStore from "@/store/modules/user"

const { proxy } = getCurrentInstance()
const channels = ref([])
const hasEdit = computed(() => useUserStore().permissions.includes("*:*:*") || useUserStore().permissions.includes("notify:channel:edit"))

const labels = {
  host: "SMTP 伺服器", port: "連接埠", enableSsl: "使用 SSL／TLS", userName: "帳號", password: "密碼", fromAddress: "寄件者信箱", fromName: "寄件者名稱",
  channelAccessToken: "Channel access token", channelSecret: "Channel secret", appId: "AppID", appSecret: "AppSecret", token: "伺服器設定 Token"
}
const hints = {
  host: "例如 smtp.gmail.com", port: "例如 587", fromAddress: "留空則使用帳號",
  channelAccessToken: "LINE Messaging API 的長期權杖", channelSecret: "用來驗證 LINE 回呼的簽章",
  appId: "公眾號的 AppID", appSecret: "公眾號的 AppSecret", token: "與公眾號後台填的 Token 相同（驗證回呼用）"
}

function load() {
  listChannel().then(res => { channels.value = res.data })
}
function webhookUrl(ch) { return location.origin + ch.webhook }
function copy(text) { navigator.clipboard?.writeText(text).then(() => proxy.$modal.msgSuccess("已複製")) }
function save(ch) {
  return saveChannel(ch.channelType, { enabled: ch.enabled, config: ch.config }).then(() => {
    proxy.$modal.msgSuccess("已儲存")
    load()
  }).catch(() => load())
}
function test(ch) {
  save(ch).then(() => testChannel(ch.channelType)).then(res => proxy.$modal.msgSuccess(res.msg)).catch(() => {})
}
load()
</script>

<style scoped>
.hint { color: #909399; font-size: 12px; line-height: 1.6; margin-top: 4px; }
</style>
