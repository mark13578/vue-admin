<template>
  <div v-if="type == 'url'">
    <el-upload
      :action="uploadUrl"
      :before-upload="handleBeforeUpload"
      :on-success="handleUploadSuccess"
      :on-error="handleUploadError"
      name="file"
      :show-file-list="false"
      :headers="headers"
      class="editor-img-uploader"
    >
      <i ref="uploadRef" class="editor-img-uploader"></i>
    </el-upload>
  </div>
  <div class="editor">
    <quill-editor
      ref="quillEditorRef"
      v-model:content="content"
      contentType="html"
      @textChange="() => $emit('update:modelValue', content)"
      @ready="onQuillReady"
      :toolbar="showToolbar ? toolbarOptions : false"
      :options="options"
      :style="styles"
    />
  </div>
</template>

<script setup>
import axios from 'axios'
import { QuillEditor } from "@vueup/vue-quill"
import "@vueup/vue-quill/dist/vue-quill.snow.css"
import { getToken } from "@/utils/auth"

const { proxy } = getCurrentInstance()

const quillEditorRef = ref()
const uploadUrl = computed(() => import.meta.env.VITE_APP_BASE_API + props.action) // 上傳的圖片伺服器地址
const headers = ref({
  Authorization: "Bearer " + getToken()
})

const props = defineProps({
  /* 圖片上傳的 API 路徑（預設是核心的 /common/upload）；自訂時搭配 imageUrl 取出圖片網址 */
  action: {
    type: String,
    default: "/common/upload"
  },
  /* 由上傳回應取出要插入的圖片網址（預設：核心 API 的 fileName 加上 API 前綴） */
  imageUrl: {
    type: Function,
    default: (res) => import.meta.env.VITE_APP_BASE_API + res.fileName
  },
  /* 編輯器的內容 */
  modelValue: {
    type: String
  },
  /* 高度 */
  height: {
    type: Number,
    default: null
  },
  /* 最小高度 */
  minHeight: {
    type: Number,
    default: null
  },
  /* 只讀 */
  readOnly: {
    type: Boolean,
    default: false
  },
  /* 上傳檔案大小限制(MB) */
  fileSize: {
    type: Number,
    default: 5
  },
  /* 型別（base64格式、url格式） */
  type: {
    type: String,
    default: "url"
  },
  // 是否顯示工具欄
  showToolbar: {
    type: Boolean,
    default: true
  }
})

// 工具欄配置
const toolbarOptions = [
  ['bold', 'italic', 'underline', 'strike'],
  ['blockquote', 'code-block'],
  [{ list: 'ordered' }, { list: 'bullet' }],
  [{ indent: '-1' }, { indent: '+1' }],
  [{ size: ['small', false, 'large', 'huge'] }],
  [{ header: [1, 2, 3, 4, 5, 6, false] }],
  [{ color: [] }, { background: [] }],
  [{ align: [] }],
  ['clean'],
  ['link', 'image', 'video']
]

const options = ref({
  theme: "snow",
  bounds: document.body,
  debug: "warn",
  modules: {},
  placeholder: "請輸入內容",
  readOnly: props.readOnly
})

const styles = computed(() => {
  const style = {}
  if (props.minHeight) {
    style.minHeight = `${props.minHeight}px`
  }
  if (props.height) {
    style.height = `${props.height}px`
  }
  return style
})

const content = ref("")
watch(() => props.modelValue, (v) => {
  if (v !== content.value) {
    content.value = v == undefined ? "<p></p>" : v
  }
}, { immediate: true })

// 如果設定了上傳地址則自定義圖片上傳事件
let quillInstance = null
let quillRoot = null
function onQuillReady(quill) {
  if (!quill) return
  quillInstance = quill
  if (props.showToolbar && props.type === 'url') {
    const toolbar = quill.getModule('toolbar')
    if (toolbar) {
      toolbar.addHandler('image', (value) => {
        if (value) {
          proxy.$refs.uploadRef?.click()
        } else {
          quill.format('image', false)
        }
      })
    }
    quillRoot = quill.root
    quillRoot.addEventListener('paste', handlePasteCapture, true)
  }
}

onBeforeUnmount(() => {
  if (quillRoot) {
    quillRoot.removeEventListener('paste', handlePasteCapture, true)
    quillRoot = null
  }
})

// 上傳前校檢格式和大小
function handleBeforeUpload(file) {
  const type = ["image/jpeg", "image/jpg", "image/png", "image/svg"]
  const isJPG = type.includes(file.type)
  //檢驗檔案格式
  if (!isJPG) {
    proxy.$modal.msgError(`圖片格式錯誤!`)
    return false
  }
  // 校檢檔案大小
  if (props.fileSize) {
    const isLt = file.size / 1024 / 1024 < props.fileSize
    if (!isLt) {
      proxy.$modal.msgError(`上傳檔案大小不能超過 ${props.fileSize} MB!`)
      return false
    }
  }
  return true
}

// 上傳成功處理
function handleUploadSuccess(res, file) {
  // 如果上傳成功
  if (res.code == 200) {
    // 獲取富文本例項
    const quill = quillInstance || toRaw(quillEditorRef.value)?.getQuill()
    if (!quill) return
    // 獲取游標位置
    let length = quill.selection.savedRange.index
    // 插入圖片，res.url為伺服器返回的圖片連結地址
    quill.insertEmbed(length, "image", props.imageUrl(res))
    // 調整游標到最後
    quill.setSelection(length + 1)
  } else {
    proxy.$modal.msgError("圖片插入失敗")
  }
}

// 上傳失敗處理
function handleUploadError() {
  proxy.$modal.msgError("圖片插入失敗")
}

// 複製貼上圖片處理
function handlePasteCapture(e) {
  const clipboard = e.clipboardData || window.clipboardData
  if (clipboard && clipboard.items) {
    for (let i = 0; i < clipboard.items.length; i++) {
      const item = clipboard.items[i]
      if (item.type.indexOf('image') !== -1) {
        e.preventDefault()
        const file = item.getAsFile()
        insertImage(file)
      }
    }
  }
}

function insertImage(file) {
  const formData = new FormData()
  formData.append("file", file)
  axios.post(uploadUrl.value, formData, { headers: { "Content-Type": "multipart/form-data", Authorization: headers.value.Authorization } }).then(res => {
    handleUploadSuccess(res.data)
  })
}
</script>

<style>
.editor-img-uploader {
  display: none;
}
.editor, .ql-toolbar {
  white-space: pre-wrap !important;
  line-height: normal !important;
}
.quill-img {
  display: none;
}
.ql-snow .ql-tooltip[data-mode="link"]::before {
  content: "請輸入連結地址:";
}
.ql-snow .ql-tooltip.ql-editing a.ql-action::after {
  border-right: 0px;
  content: "儲存";
  padding-right: 0px;
}
.ql-snow .ql-tooltip[data-mode="video"]::before {
  content: "請輸入影片地址:";
}
.ql-snow .ql-picker.ql-size .ql-picker-label::before,
.ql-snow .ql-picker.ql-size .ql-picker-item::before {
  content: "14px";
}
.ql-snow .ql-picker.ql-size .ql-picker-label[data-value="small"]::before,
.ql-snow .ql-picker.ql-size .ql-picker-item[data-value="small"]::before {
  content: "10px";
}
.ql-snow .ql-picker.ql-size .ql-picker-label[data-value="large"]::before,
.ql-snow .ql-picker.ql-size .ql-picker-item[data-value="large"]::before {
  content: "18px";
}
.ql-snow .ql-picker.ql-size .ql-picker-label[data-value="huge"]::before,
.ql-snow .ql-picker.ql-size .ql-picker-item[data-value="huge"]::before {
  content: "32px";
}
.ql-snow .ql-picker.ql-header .ql-picker-label::before,
.ql-snow .ql-picker.ql-header .ql-picker-item::before {
  content: "文本";
}
.ql-snow .ql-picker.ql-header .ql-picker-label[data-value="1"]::before,
.ql-snow .ql-picker.ql-header .ql-picker-item[data-value="1"]::before {
  content: "標題1";
}
.ql-snow .ql-picker.ql-header .ql-picker-label[data-value="2"]::before,
.ql-snow .ql-picker.ql-header .ql-picker-item[data-value="2"]::before {
  content: "標題2";
}
.ql-snow .ql-picker.ql-header .ql-picker-label[data-value="3"]::before,
.ql-snow .ql-picker.ql-header .ql-picker-item[data-value="3"]::before {
  content: "標題3";
}
.ql-snow .ql-picker.ql-header .ql-picker-label[data-value="4"]::before,
.ql-snow .ql-picker.ql-header .ql-picker-item[data-value="4"]::before {
  content: "標題4";
}
.ql-snow .ql-picker.ql-header .ql-picker-label[data-value="5"]::before,
.ql-snow .ql-picker.ql-header .ql-picker-item[data-value="5"]::before {
  content: "標題5";
}
.ql-snow .ql-picker.ql-header .ql-picker-label[data-value="6"]::before,
.ql-snow .ql-picker.ql-header .ql-picker-item[data-value="6"]::before {
  content: "標題6";
}
.ql-snow .ql-picker.ql-font .ql-picker-label::before,
.ql-snow .ql-picker.ql-font .ql-picker-item::before {
  content: "標準字型";
}
.ql-snow .ql-picker.ql-font .ql-picker-label[data-value="serif"]::before,
.ql-snow .ql-picker.ql-font .ql-picker-item[data-value="serif"]::before {
  content: "襯線字型";
}
.ql-snow .ql-picker.ql-font .ql-picker-label[data-value="monospace"]::before,
.ql-snow .ql-picker.ql-font .ql-picker-item[data-value="monospace"]::before {
  content: "等寬字型";
}
</style>
