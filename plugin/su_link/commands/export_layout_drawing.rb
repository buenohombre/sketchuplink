require 'securerandom'
require 'tmpdir'
require_relative 'base'
require_relative '../layout_exporter'

module SketchupLink
  module Commands
    # Renders a declarative LayOut drawing document (composed in C#) into a native
    # SketchUp LayOut (.layout) file using SketchUp's embedded LayOut Ruby API.
    class ExportLayoutDrawing < Base
      def execute(request)
        require_keys_with_optional(request, %i[command document session_token], %i[output_path])
        authenticate(request)

        document = request[:document]
        raise ArgumentError, 'document must be a JSON object.' unless document.is_a?(Hash)

        pages = document[:pages]
        raise ArgumentError, 'document.pages must be a non-empty JSON array.' unless pages.is_a?(Array) && !pages.empty?

        output_path = request[:output_path]
        if output_path.nil? || output_path.to_s.strip.empty?
          output_path = File.join(Dir.tmpdir, 'SketchupLink', "drawing_#{SecureRandom.hex(8)}.layout")
        end

        result = LayoutExporter.new(document, model: Sketchup.active_model).export(output_path)
        response('export_layout_drawing', result)
      end
    end
  end
end
