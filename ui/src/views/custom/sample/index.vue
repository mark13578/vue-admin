<template>
  <div class="app-container">
    <el-card shadow="never">
      <template #header>範例模組</template>
      <p>這個頁面放在 <code>ui/src/views/custom/sample/index.vue</code>，選單的元件路徑填 <code>custom/sample/index</code>。</p>
      <el-button type="primary" :loading="loading" @click="hello">呼叫擴充模組的 API</el-button>
      <p v-if="message" style="margin-top: 16px">{{ message }}</p>
    </el-card>
  </div>
</template>

<script setup name="SampleHello">
import { sayHello } from "@/api/custom/sample"

const loading = ref(false)
const message = ref("")

function hello() {
  loading.value = true
  sayHello().then(res => { message.value = res.data }).finally(() => { loading.value = false })
}
</script>
