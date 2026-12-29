import resolve from "@rollup/plugin-node-resolve";
import commonjs from "@rollup/plugin-commonjs";

export default [
  {
    input: "src/butterchurn.js",
    output: {
      file: "dist/butterchurn.min.js",
      format: "umd",
      name: "butterchurn"
    },
    plugins: [resolve(), commonjs()]
  },
  {
    input: "src/butterchurnPresets.js",
    output: {
      file: "dist/butterchurnPresets.min.js",
      format: "umd",
      name: "butterchurnPresets"
    },
    plugins: [resolve(), commonjs()]
  }
];