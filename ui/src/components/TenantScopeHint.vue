<template>
  <el-alert
    v-if="userStore.actingTenant"
    class="tenant-scope-hint"
    type="info"
    show-icon
    :closable="false"
  >
    <template #title>
      目前在租戶「{{ userStore.actingTenant.tenantName }}」（{{ userStore.actingTenant.tenantCode }}）
    </template>
    {{ what }}依租戶分開，這裡只顯示這個租戶自己的資料；平台管理員的登入與操作屬於預設租戶，不會出現在這裡。
    所以這個租戶還沒有人登入或操作時，表格是空的。要查看其他租戶或預設租戶，請先按上方「目前在…」離開。
  </el-alert>
</template>

<script setup>
import useUserStore from '@/store/modules/user'

defineProps({
  // 這個頁面在看什麼，例如「登入紀錄」「線上使用者」
  what: { type: String, default: '這裡的資料' }
})
const userStore = useUserStore()
</script>

<style scoped>
.tenant-scope-hint {
  margin-bottom: 12px;
}
</style>
